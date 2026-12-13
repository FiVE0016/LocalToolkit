using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace LocalToolkit;

/// <summary>Read-only AutoDuty activity for the sheathed pause and approach decisions.</summary>
internal sealed class DutyActivity
{
    internal enum State { Unknown, Idle, Route, Navigation }

    private static readonly string[] Helpers =
        ["GotoHelper", "GotoInnHelper", "GotoBarracksHelper", "GotoHousingHelper", "MapHelper"];
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic;
    private readonly IDalamudPluginInterface? pi;
    private readonly Signal stopped;
    private readonly Signal looping;
    private readonly Signal navigating;
    private readonly PropertyInfo? plugin;
    private readonly int stageStopped, stagePaused, stageLooping;
    private readonly int flagPaused, flagLooping, flagNavigating;
    private readonly int helperIdle, helperRunning;
    private DateTime sampled;
    private State last;

    internal Assembly Assembly { get; }
    public PropertyInfo? Stage { get; }
    public PropertyInfo? States { get; }
    public FieldInfo[] NavigationStates { get; }
    internal bool Complete => Stage != null && States != null && NavigationStates.Length == Helpers.Length;

    internal DutyActivity(Assembly assembly, IDalamudPluginInterface? pi, Action<Exception, string> warn)
    {
        if (assembly.GetName().Name != "AutoDuty") throw new ArgumentException(nameof(assembly));
        Assembly = assembly;
        this.pi = pi;
        stopped = new(pi, "AutoDuty.IsStopped", warn);
        looping = new(pi, "AutoDuty.IsLooping", warn);
        navigating = new(pi, "AutoDuty.IsNavigating", warn);

        // Pause can leave both IPC flags set. Between loops, both flags may be clear.
        // Resolve the extra markers by name once per load, including changed enum values.
        var type = assembly.GetType("AutoDuty.AutoDuty");
        plugin = type?.GetProperty("Plugin", Members | BindingFlags.Static);
        if (plugin?.GetMethod != null && plugin.PropertyType == type && plugin.GetIndexParameters().Length == 0)
        {
            var stage = EnumProperty(type, "Stage");
            if (Number(stage?.PropertyType, "Stopped", out stageStopped) &&
                Number(stage?.PropertyType, "Paused", out stagePaused) &&
                Number(stage?.PropertyType, "Looping", out stageLooping) &&
                stageStopped != stagePaused && stageStopped != stageLooping && stagePaused != stageLooping)
                Stage = stage;

            var states = EnumProperty(type, "States");
            if (Number(states?.PropertyType, "Paused", out flagPaused) &&
                Number(states?.PropertyType, "Looping", out flagLooping) &&
                Number(states?.PropertyType, "Navigating", out flagNavigating) &&
                int.IsPow2(flagPaused) && int.IsPow2(flagLooping) && int.IsPow2(flagNavigating) &&
                flagPaused != flagLooping && flagPaused != flagNavigating && flagLooping != flagNavigating)
                States = states;
        }

        // AutoDuty.IsNavigating covers the duty path, not standalone travel helpers.
        var action = assembly.GetType("AutoDuty.Data.Enums+ActionState");
        NavigationStates = Number(action, "None", out helperIdle) && Number(action, "Running", out helperRunning) &&
            helperIdle != helperRunning
            ? Helpers.Select(name => assembly.GetType("AutoDuty.Helpers." + name)
                ?.GetField("State", Members | BindingFlags.Static | BindingFlags.FlattenHierarchy))
                .OfType<FieldInfo>().Where(field => field.FieldType == action)
                .DistinctBy(field => field.DeclaringType).ToArray()
            : [];
    }

    private static PropertyInfo? EnumProperty(Type type, string name)
    {
        var property = type.GetProperty(name, Members | BindingFlags.Instance);
        return property?.GetMethod != null && property.PropertyType.IsEnum &&
            property.GetIndexParameters().Length == 0 ? property : null;
    }

    private static bool Number(Type? type, string name, out int value)
    {
        value = 0;
        if (type?.IsEnum != true || !Enum.TryParse(type, name, out var member)) return false;
        value = Convert.ToInt32(member);
        return true;
    }

    internal State Read(DateTime frame)
    {
        // Several combat hooks ask in one update. Never carry a result into the next frame or assembly.
        if (frame != default && frame == sampled) return last;
        sampled = frame;
        last = State.Unknown;
        if (pi != null && pi.GetPlugin(Assembly) is not { IsLoaded: true, InternalName: "AutoDuty" }) return last;

        var known = stopped.Read() == true;
        if (!known && Stage != null && States != null && plugin?.GetValue(null) is { } instance)
        {
            var stage = Stage.GetValue(instance);
            if (stage != null && Enum.IsDefined(Stage.PropertyType, stage))
            {
                if (IsRunningDuty(Convert.ToInt32(stage), Convert.ToInt32(States.GetValue(instance))))
                    return last = State.Route;
                known = true;
            }
        }

        known &= NavigationStates.Length == Helpers.Length;
        foreach (var field in NavigationStates)
        {
            var value = Convert.ToInt32(field.GetValue(null));
            if (value == helperRunning) return last = State.Navigation;
            if (value != helperIdle) known = false;
        }
        // Unknown never pauses a running route or grants permission to take over navigation.
        return last = known ? State.Idle : State.Unknown;
    }

    private bool IsRunningDuty(int stage, int flags) =>
        stage != stageStopped && stage != stagePaused && (flags & flagPaused) == 0 &&
        (stage == stageLooping || (looping.Read() ?? (flags & flagLooping) != 0) ||
         (navigating.Read() ?? (flags & flagNavigating) != 0));

    private sealed class Signal(IDalamudPluginInterface? pi, string name, Action<Exception, string> warn)
    {
        private ICallGateSubscriber<bool>? channel;
        private long retryAt;

        internal bool? Read()
        {
            if (pi == null || Environment.TickCount64 < retryAt) return null;
            try
            {
                channel ??= pi.GetIpcSubscriber<bool>(name);
                return channel.HasFunction ? channel.InvokeFunc() : null;
            }
            catch (Exception error)
            {
                channel = null;
                retryAt = Environment.TickCount64 + 5_000;
                warn(error, $"{name} 暂不可用，使用本地状态补充判断。");
                return null;
            }
        }
    }
}
