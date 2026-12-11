using System.Collections;
using System.Numerics;
using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class BossRotationTargetAdapter : IDisposable
{
    private const ulong GameDefaultTarget = 0xE0000000;
    private const ulong BlockedTarget = ulong.MaxValue;
    private static BossRotationTargetAdapter? activeAdapter;
    [ThreadStatic] private static RotationScope? rotation;

    private readonly IDalamudPluginInterface pi;
    private readonly IPluginLog log;
    private readonly Func<bool> active;
    private readonly Func<ulong> lockedId;
    private readonly Func<uint, ulong, Vector3, ulong> routeWithoutCoordinator;
    private readonly Func<uint, bool>? delayAction;
    private readonly Func<bool>? combatAssistanceEnabled;
    private readonly Func<ulong, IEnumerable<ulong>, bool>? pauseForInvincibility;
    private readonly Func<uint, ulong, IEnumerable<ulong>, ulong>? routeAutomaticAttack;
    private readonly ICallGateSubscriber<uint, ulong, bool, Vector3, ulong> route;
    private readonly List<(MethodInfo Target, MethodInfo Callback)> installed = [];
    private Bindings? bound;
    private object? harmony;
    private MethodInfo? unpatch;
    private long nextCheck;
    private long nextWarning;
    private string? problem;

    internal BossRotationTargetAdapter(IDalamudPluginInterface pi, IPluginLog log,
        Func<bool> active, Func<ulong> lockedId, Func<uint, ulong, Vector3, ulong> routeWithoutCoordinator,
        Func<uint, bool>? delayAction = null, Func<bool>? combatAssistanceEnabled = null,
        Func<ulong, IEnumerable<ulong>, bool>? pauseForInvincibility = null,
        Func<uint, ulong, IEnumerable<ulong>, ulong>? routeAutomaticAttack = null)
    {
        this.pi = pi;
        this.log = log;
        this.active = active;
        this.lockedId = lockedId;
        this.routeWithoutCoordinator = routeWithoutCoordinator;
        this.delayAction = delayAction;
        this.combatAssistanceEnabled = combatAssistanceEnabled;
        this.pauseForInvincibility = pauseForInvincibility;
        this.routeAutomaticAttack = routeAutomaticAttack;
        route = pi.GetIpcSubscriber<uint, ulong, bool, Vector3, ulong>(
            "MovementCastCoordinator.ManualTargetGuard.RouteKnownAction");
    }

    internal bool Ready => bound != null;

    internal string? Refresh()
    {
        if (bound is { } current && pi.GetPlugin(current.Assembly) is { IsLoaded: true })
            return problem;

        var now = Environment.TickCount64;
        if (now < nextCheck)
            return problem;
        nextCheck = now + 2_000;

        try
        {
            RemovePatches();
            problem = null;
            bool unverifiedLoaded = false;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name is not ("BossMod" or "BossModReborn") ||
                    pi.GetPlugin(assembly) is not { IsLoaded: true })
                    continue;

                if (!BossTargetPriorityAdapter.Supports(assembly))
                {
                    unverifiedLoaded = true;
                    continue;
                }

                Install(Bindings.Create(assembly));
                log.Information("BossMod 自动施放对象协调已就绪。");
            }
            if (unverifiedLoaded)
                problem = "有 BossMod 版本尚未验证，暂无法协调它的自动施放。";
        }
        catch (Exception error)
        {
            Report(error);
            problem = "暂时无法协调 BossMod 自动施放。";
        }
        return problem;
    }

    private void Install(Bindings binding)
    {
        var assembly = BossTargetPriorityAdapter.LoadVerifiedHarmony();
        var harmonyType = assembly.GetType("HarmonyLib.Harmony", throwOnError: true)!;
        var methodType = assembly.GetType("HarmonyLib.HarmonyMethod", throwOnError: true)!;
        harmony = Activator.CreateInstance(harmonyType, "local.localtoolkit.bossmod-rotation-target")!;
        unpatch = harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!;
        var patch = harmonyType.GetMethod("Patch", [typeof(MethodBase), methodType, methodType, methodType, methodType])!;

        void Apply(MethodInfo method, string prefixName, string? finalizerName = null)
        {
            const BindingFlags callbackFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var prefix = typeof(BossRotationTargetAdapter).GetMethod(prefixName, callbackFlags)!;
            var finalizer = finalizerName == null ? null
                : typeof(BossRotationTargetAdapter).GetMethod(finalizerName, callbackFlags)!;
            installed.Add((method, prefix));
            if (finalizer != null)
                installed.Add((method, finalizer));
            patch.Invoke(harmony, [method, Activator.CreateInstance(methodType, prefix), null, null,
                finalizer == null ? null : Activator.CreateInstance(methodType, finalizer)]);
        }

        try
        {
            Apply(binding.Update, nameof(BeginRotation), nameof(EndRotation));
            Apply(binding.Push, nameof(RouteProposal));
            Apply(binding.Execute, nameof(CheckExecution));
            bound = binding;
            Volatile.Write(ref activeAdapter, this);
        }
        catch
        {
            RemovePatches();
            throw;
        }
    }

    private static bool BeginRotation(object __instance, out RotationScope? __state)
    {
        __state = null;
        var owner = Volatile.Read(ref activeAdapter);
        if (owner?.bound is not { } binding)
            return true;

        try
        {
            var manualPriority = owner.active();
            var combatAssistance = owner.combatAssistanceEnabled?.Invoke() == true;
            if (!manualPriority && !combatAssistance)
                return true;

            var hints = binding.Hints.GetValue(__instance)!;
            var locked = manualPriority ? owner.lockedId() : 0;
            if (combatAssistance && owner.ShouldPause(locked, binding, hints))
                return false;

            var actors = binding.Actors.GetValue(binding.World.GetValue(__instance))!;
            var queue = binding.HintQueue.GetValue(hints)!;
            var previous = binding.ForcedTarget.GetValue(hints);
            object? substitute = null;
            if (locked != 0)
            {
                var target = binding.Find.Invoke(actors, [locked]);
                if (binding.IsValidEnemy(target))
                    substitute = target;
            }
            else if (manualPriority && previous == null && binding.Player.GetValue(__instance) is { } player &&
                binding.InCombat.GetValue(player) is true &&
                binding.TargetId.GetValue(player) is ulong targetId && targetId is 0 or GameDefaultTarget)
            {
                var candidate = binding.Resolve.Invoke(__instance, [binding.HighestPriority, binding.Nearest]);
                if (binding.IsValidEnemy(candidate))
                    substitute = candidate;
            }

            __state = new RotationScope(owner, binding, rotation, actors, hints, queue, previous, substitute);
            rotation = __state;
            if (substitute != null && !ReferenceEquals(previous, substitute))
                binding.ForcedTarget.SetValue(hints, substitute);
        }
        catch (Exception error) { owner.Report(error); }
        return true;
    }

    private static void EndRotation(RotationScope? __state)
    {
        if (__state == null)
            return;
        rotation = __state.Previous;
        try
        {
            if (__state.Substitute != null &&
                ReferenceEquals(__state.Binding.ForcedTarget.GetValue(__state.Hints), __state.Substitute))
                __state.Binding.ForcedTarget.SetValue(__state.Hints, __state.OriginalTarget);
        }
        catch (Exception error) { __state.Owner.Report(error); }
    }

    private static bool RouteProposal(object __instance, object[] __args)
    {
        if (rotation is not { } scope || !ReferenceEquals(__instance, scope.Queue) || __args[9] is true)
            return true;

        try
        {
            var binding = scope.Binding;
            if (!binding.TrySpellId(__args[0], out var actionId))
                return true;

            var owner = scope.Owner;
            var manuallyLocked = owner.active() && owner.lockedId() != 0;
            var requested = __args[1] is { } target ? (ulong)binding.InstanceId.GetValue(target)! : GameDefaultTarget;
            var routed = manuallyLocked ? owner.Route(actionId, requested, (Vector3)__args[7]) : requested;
            if (owner.combatAssistanceEnabled?.Invoke() == true &&
                owner.routeAutomaticAttack is { } routeAttack)
            {
                var observed = routed == BlockedTarget && manuallyLocked ? owner.lockedId() : routed;
                var checkedTarget = routeAttack(actionId, observed,
                    manuallyLocked ? [] : binding.PotentialTargetIds(scope.Hints, alternativesOnly: true));
                if (routed != BlockedTarget)
                    routed = manuallyLocked && checkedTarget != routed ? BlockedTarget : checkedTarget;
            }

            if (routed == BlockedTarget)
                return false;
            if (routed == requested)
                return true;
            if (binding.Find.Invoke(scope.Actors, [routed]) is not { } replacement)
                return false;
            __args[1] = replacement;
            return true;
        }
        catch (Exception error)
        {
            scope.Owner.Report(error);
            return false;
        }
    }

    private static bool CheckExecution(object __instance, object __0, ulong __1, Vector3 __2)
    {
        var owner = Volatile.Read(ref activeAdapter);
        if (owner?.bound is not { } binding)
            return true;

        try
        {
            var locked = owner.active() ? owner.lockedId() : 0;
            var combatAssistance = owner.combatAssistanceEnabled?.Invoke() == true;
            if (owner.delayAction == null && locked == 0 && !combatAssistance)
                return true;

            // Manual entries use this same method. Their explicit queue marker is authoritative.
            if (binding.AutoQueue.GetValue(__instance) is not { } entry ||
                binding.Manual.GetValue(entry) is not false)
                return true;

            // A proposal gathered before the pause can still be in AutoQueue.
            if (combatAssistance && owner.ShouldPause(locked, binding, binding.ExecutionHints?.GetValue(__instance)))
                return false;
            if (!binding.TrySpellId(__0, out var actionId))
                return true;

            if (owner.delayAction?.Invoke(actionId) == true)
                return false;

            var routeAttack = combatAssistance ? owner.routeAutomaticAttack : null;
            // BossMod already checked the requested target for this entry. Do not replace it here.
            return (locked == 0 || owner.Route(actionId, __1, __2) == __1) &&
                (routeAttack == null || routeAttack(actionId, __1, []) == __1);
        }
        catch (Exception error)
        {
            owner.Report(error);
            return true;
        }
    }

    private bool ShouldPause(ulong locked, Bindings binding, object? hints) =>
        pauseForInvincibility is { } pause && (hints != null || locked != 0) &&
        pause(locked, hints == null ? [] : binding.PotentialTargetIds(hints, alternativesOnly: false));

    private ulong Route(uint actionId, ulong target, Vector3 position)
    {
        try { return route.HasFunction ? route.InvokeFunc(actionId, target, true, position) : routeWithoutCoordinator(actionId, target, position); }
        catch (Exception error) { Report(error); return BlockedTarget; }
    }

    private void Report(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "暂时无法协调 BossMod 自动施放。");
    }

    private void RemovePatches()
    {
        if (ReferenceEquals(Volatile.Read(ref activeAdapter), this))
            Volatile.Write(ref activeAdapter, null);
        bound = null;
        for (var index = installed.Count - 1; index >= 0; index--)
        {
            var (target, callback) = installed[index];
            try { unpatch!.Invoke(harmony, [target, callback]); }
            catch (Exception error) { Report(error); }
        }
        installed.Clear();
        harmony = null;
        unpatch = null;
    }

    public void Dispose() => RemovePatches();

    private sealed record RotationScope(BossRotationTargetAdapter Owner, Bindings Binding, RotationScope? Previous,
        object Actors, object Hints, object Queue, object? OriginalTarget, object? Substitute);

    private sealed record PotentialTargetBindings(FieldInfo List, FieldInfo Actor, PropertyInfo Priority)
    {
        internal static PotentialTargetBindings? Create(Type hints)
        {
            var enemy = hints.GetNestedType("Enemy");
            return hints.GetField("PotentialTargets") is { } list && enemy?.GetField("Actor") is { } actor &&
                enemy.GetProperty("Priority") is { } priority ? new(list, actor, priority) : null;
        }
    }

    private sealed record Bindings(Assembly Assembly, MethodInfo Update, MethodInfo Push, MethodInfo Execute,
        MethodInfo Find, MethodInfo Resolve, FieldInfo Hints, FieldInfo HintQueue, FieldInfo ForcedTarget,
        FieldInfo Actors, FieldInfo InstanceId, FieldInfo InCombat, FieldInfo TargetId, FieldInfo Targetable,
        FieldInfo IsDead, FieldInfo IsDestroyed, FieldInfo IsAlly, PropertyInfo World, PropertyInfo Player,
        PropertyInfo AutoQueue, PropertyInfo Manual, PropertyInfo ActionRaw, object HighestPriority, int Nearest,
        PotentialTargetBindings? PotentialTargets, FieldInfo? ExecutionHints)
    {
        internal static Bindings Create(Assembly assembly)
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type Type(string name) => assembly.GetType("BossMod." + name, throwOnError: true)!;
            var manager = Type("Autorotation.RotationModuleManager");
            var strategy = Type("Autorotation.StrategyTarget");
            var enemySelection = Type("Autorotation.StrategyEnemySelection");
            var queue = Type("ActionQueue");
            var action = Type("ActionID");
            var actor = Type("Actor");
            var hints = Type("AIHints");
            var actionManager = Type("ActionManagerEx");
            var angle = typeof(Nullable<>).MakeGenericType(Type("Angle"));
            var entry = queue.GetNestedType("Entry")!;
            var executionHints = actionManager.GetField("<hints>P", privateInstance) ?? actionManager.GetField("_hints", privateInstance);
            var binding = new Bindings(assembly,
                manager.GetMethod("Update", [typeof(float), typeof(bool), typeof(bool)])!,
                queue.GetMethod("Push", [action, actor, typeof(float), typeof(float), typeof(float), typeof(float),
                    typeof(float), typeof(Vector3), angle, typeof(bool), typeof(bool)])!,
                actionManager.GetMethod("ExecuteAction", privateInstance, [action, typeof(ulong), typeof(Vector3)])!,
                Type("ActorState").GetMethod("Find", [typeof(ulong)])!,
                manager.GetMethod("ResolveTargetOverride", [strategy, typeof(int)])!,
                manager.GetField("Hints")!, hints.GetField("ActionsToExecute")!, hints.GetField("ForcedTarget")!,
                Type("WorldState").GetField("Actors")!, actor.GetField("InstanceID")!, actor.GetField("InCombat")!,
                actor.GetField("TargetID")!, actor.GetField("IsTargetable")!, actor.GetField("IsDead")!,
                actor.GetField("IsDestroyed")!, actor.GetField("IsAlly")!, manager.GetProperty("WorldState")!,
                manager.GetProperty("Player")!, actionManager.GetProperty("AutoQueue")!, entry.GetProperty("Manual")!,
                action.GetProperty("Raw")!, Enum.Parse(strategy, "EnemyWithHighestPriority"),
                Convert.ToInt32(Enum.Parse(enemySelection, "Closest")), PotentialTargetBindings.Create(hints),
                executionHints?.FieldType == hints ? executionHints : null);
            if (BossTargetPriorityAdapter.IsBossMod75819(assembly) &&
                (!Matches(binding.Update, typeof(void), 861) || !Matches(binding.Push, typeof(void), 36) ||
                 !Matches(binding.Execute, typeof(bool), 376) || binding.ExecutionHints == null ||
                 binding.PotentialTargets == null || binding.Manual?.PropertyType != typeof(bool) ||
                 binding.AutoQueue?.PropertyType != entry))
                throw new InvalidOperationException("BossMod 的自动施放队列与已验证的结构不一致。");
            return binding;
        }

        private static bool Matches(MethodInfo? method, Type returnType, int size) =>
            method?.ReturnType == returnType && method.GetMethodBody()?.GetILAsByteArray()?.Length == size;

        internal bool TrySpellId(object action, out uint actionId)
        {
            // The verified ActionID stores the action type in its upper byte. Spell is 1.
            var raw = (uint)ActionRaw.GetValue(action)!;
            actionId = raw & 0xFFFFFF;
            return raw >> 24 == 1 && actionId != 0;
        }

        internal bool IsValidEnemy(object? actor) => actor != null &&
            Targetable.GetValue(actor) is true && IsDead.GetValue(actor) is false &&
            IsDestroyed.GetValue(actor) is false && IsAlly.GetValue(actor) is false;

        internal IEnumerable<ulong> PotentialTargetIds(object hints, bool alternativesOnly)
        {
            if (PotentialTargets is not { } binding || binding.List.GetValue(hints) is not IEnumerable candidates)
                yield break;

            foreach (var candidate in candidates)
            {
                if (candidate == null || (alternativesOnly && binding.Priority.GetValue(candidate) is not (int and >= 0)) ||
                    binding.Actor.GetValue(candidate) is not { } actor || !IsValidEnemy(actor) ||
                    InstanceId.GetValue(actor) is not ulong id || id is 0 or GameDefaultTarget)
                    continue;
                yield return id;
            }
        }
    }
}
