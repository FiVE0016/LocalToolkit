using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace LocalToolkit.MovementCast;

/// <summary>Reads Boss Mod cast and movement hints on the framework thread.</summary>
internal sealed class BossMovement
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly ICallGateSubscriber<float> rebornCastTime;
    private readonly ICallGateSubscriber<bool> rebornCancelMechanic;
    private readonly ICallGateSubscriber<bool> rebornCancelMechanicAi;
    private readonly ICallGateSubscriber<bool> rebornMovement;
    private readonly ICallGateSubscriber<bool> subscriber;
    private readonly object? channel;
    private readonly PropertyInfo? function;
    // A reload installs a new delegate. A binding cannot keep an unloaded provider alive.
    private readonly ConditionalWeakTable<Delegate, Reader> readers = new();

    public string? ProviderName { get; private set; }

    public BossMovement(IDalamudPluginInterface pi)
    {
        rebornCastTime = pi.GetIpcSubscriber<float>("BossMod.Hints.MaxCastTime");
        rebornCancelMechanic = pi.GetIpcSubscriber<bool>("BossMod.Hints.ForceCancelCastMechanic");
        rebornCancelMechanicAi = pi.GetIpcSubscriber<bool>("BossMod.Hints.ForceCancelCastMechanicAI");
        rebornMovement = pi.GetIpcSubscriber<bool>("BossMod.Movement.IsMoving");
        subscriber = pi.GetIpcSubscriber<bool>("BossMod.Rotation.ActionQueue.HasEntries");
        channel = subscriber.GetType().GetProperty("Channel", Instance)?.GetValue(subscriber);
        function = channel?.GetType().GetProperty("Func", Instance);
    }

    public bool TryGetCastWindow(out float seconds)
    {
        seconds = float.MaxValue;
        ProviderName = null;
        try
        {
            if (rebornCastTime.HasFunction && rebornCancelMechanic.HasFunction &&
                rebornCancelMechanicAi.HasFunction && rebornMovement.HasFunction)
            {
                float maxCastTime = rebornCastTime.InvokeFunc();
                bool cancelForMechanic = rebornCancelMechanic.InvokeFunc() || rebornCancelMechanicAi.InvokeFunc();
                bool movementRequested = maxCastTime == 0 && rebornMovement.InvokeFunc();
                seconds = RebornCastBudget.Evaluate(maxCastTime, cancelForMechanic, movementRequested);
                ProviderName = "Boss Mod Reborn";
                return seconds < float.MaxValue;
            }

            if (!subscriber.HasFunction || function?.GetValue(channel) is not Delegate provider)
                return false;
            var reader = readers.GetValue(provider, static p => new Reader(p));
            if (!reader.Read(out seconds))
                return false;
            ProviderName = "Boss Mod";
            return seconds < float.MaxValue;
        }
        catch (Exception)
        {
            // BossMod can unload between the IPC presence check and reading its state.
            // A changed layout or missing signal must never block a cast.
            return false;
        }
    }

    private sealed class Reader
    {
        private readonly object? rotation;
        private readonly object? hints;
        private readonly FieldInfo? activeModules;
        private readonly FieldInfo? maxCast, cancel, forced;
        private readonly List<Navigation> movementModules = new();
        private object? lastModuleList;
        private long nextRead;
        private float cached = float.MaxValue;

        public Reader(Delegate provider)
        {
            var target = provider.Target;
            var type = target?.GetType();
            if (type?.DeclaringType?.FullName != "BossMod.Services.IpcService" ||
                type.Assembly.GetName().Name != "BossMod")
                return;
            var service = type.GetField("<>4__this", Instance)?.GetValue(target);
            rotation = service?.GetType().GetField("<autorotation>P", Instance)?.GetValue(service);
            var rt = rotation?.GetType();
            if (rt?.FullName != "BossMod.Autorotation.RotationModuleManager" || rt.Assembly != type.Assembly)
                return;
            hints = rt?.GetField("Hints", Instance)?.GetValue(rotation);
            activeModules = rt?.GetField("_activeModules", Instance);
            var ht = hints?.GetType();
            if (ht?.FullName != "BossMod.AIHints" || ht.Assembly != type.Assembly) return;
            maxCast = ht?.GetField("MaxCastTime", Instance);
            cancel = ht?.GetField("WantCancelCast", Instance) ?? ht?.GetField("ForceCancelCast", Instance);
            forced = ht?.GetField("ForcedMovement", Instance);
        }

        public bool Read(out float seconds)
        {
            seconds = float.MaxValue;
            if (rotation == null || hints == null || activeModules == null ||
                maxCast?.FieldType != typeof(float) || cancel?.FieldType != typeof(bool) ||
                (forced?.FieldType != typeof(Vector3?) && forced?.FieldType != typeof(Vector3)))
                return false;
            long now = Stopwatch.GetTimestamp();
            if (now >= nextRead)
            {
                var list = activeModules.GetValue(rotation) as IList;
                if (!ReferenceEquals(lastModuleList, list))
                {
                    movementModules.Clear();
                    if (list != null)
                    {
                        foreach (var slot in list)
                        {
                            var entry = slot?.GetType().GetField("Item2")?.GetValue(slot);
                            var module = entry?.GetType().GetProperty("Module")?.GetValue(entry);
                            if (module?.GetType().FullName == "BossMod.Autorotation.MiscAI.NormalMovement")
                                movementModules.Add(new Navigation(module));
                        }
                    }
                    lastModuleList = list;
                }

                float window = (float)maxCast.GetValue(hints)!;
                cached = float.MaxValue;
                foreach (var nav in movementModules)
                {
                    float leeway = nav.Read(now);
                    if (leeway < float.MaxValue && float.IsFinite(window))
                    {
                        // Zero is also set by manual movement and by "instants only".
                        // Those do not turn a future hazard into an immediate one.
                        // A positive cast budget may shorten, never extend, its deadline.
                        float limit = window > 0 ? Math.Min(leeway, window) : leeway;
                        cached = Math.Min(cached, Math.Max(0, limit));
                    }
                }
                // In the absence of the movement rotation, require an explicit cast
                // cancellation AND a nonzero movement request from the encounter.
                // Manual movement alone can also set MaxCastTime to zero.
                if (movementModules.Count == 0 && window == 0 && (bool)cancel.GetValue(hints)! &&
                    forced.GetValue(hints) is Vector3 direction && direction.LengthSquared() > 0)
                    cached = 0;
                nextRead = now + Stopwatch.Frequency / 25;
            }
            seconds = cached;
            return true;
        }
    }

    private sealed class Navigation
    {
        private readonly object module;
        private readonly FieldInfo decision, task, destination, leeway;
        private object? lastTask;
        private long lastUpdate;

        public Navigation(object module)
        {
            this.module = module;
            var mt = module.GetType();
            decision = mt.GetField("_lastDecision", Instance)!;
            task = mt.GetField("_decisionTask", Instance)!;
            destination = decision.FieldType.GetField("Destination")!;
            leeway = decision.FieldType.GetField("LeewaySeconds")!;
        }

        public float Read(long now)
        {
            var current = task.GetValue(module);
            if (!ReferenceEquals(current, lastTask))
            {
                lastTask = current;
                lastUpdate = now;
            }
            // NormalMovement keeps its last result on some early returns. Ignore
            // old data if the planner stops publishing new decisions.
            if (current == null || now - lastUpdate > Stopwatch.Frequency / 2)
                return float.MaxValue;
            var result = decision.GetValue(module);
            if (destination.GetValue(result) == null)
                return float.MaxValue;
            var value = (float)leeway.GetValue(result)!;
            return float.IsFinite(value) ? value : float.MaxValue;
        }
    }
}
