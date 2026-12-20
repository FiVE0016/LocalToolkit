using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class BossRotationTargetAdapter : IDisposable
{
    private const ulong GameDefaultTarget = 0xE0000000;
    private const ulong BlockedTarget = ulong.MaxValue;
    private static BossRotationTargetAdapter? activeAdapter;
    private static readonly ConditionalWeakTable<Type, Action<object, float, bool, bool>> UpdateCalls = new();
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
    private readonly Func<bool>? reserveTankInvulnerability;
    private readonly ICallGateSubscriber<uint, ulong, bool, Vector3, ulong> route;
    private readonly List<(MethodInfo Target, MethodInfo Callback)> installed = [];
    private Bindings? bound;
    private object? harmony;
    private MethodInfo? unpatch;
    private long nextCheck;
    private long nextWarning;
    private long nextReservationLog;
    private string? problem;

    internal BossRotationTargetAdapter(IDalamudPluginInterface pi, IPluginLog log,
        Func<bool> active, Func<ulong> lockedId, Func<uint, ulong, Vector3, ulong> routeWithoutCoordinator,
        Func<uint, bool>? delayAction = null, Func<bool>? combatAssistanceEnabled = null,
        Func<ulong, IEnumerable<ulong>, bool>? pauseForInvincibility = null,
        Func<uint, ulong, IEnumerable<ulong>, ulong>? routeAutomaticAttack = null,
        Func<bool>? reserveTankInvulnerability = null)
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
        this.reserveTankInvulnerability = reserveTankInvulnerability;
        route = pi.GetIpcSubscriber<uint, ulong, bool, Vector3, ulong>(
            "MovementCastCoordinator.ManualTargetGuard.RouteKnownAction");
    }

    internal bool Ready => bound != null;
    internal MeleePositionalModule? Positionals { get; set; }
    internal AoePositionModule? AreaPosition { get; set; }
    internal LethalTankGuard? Emergency { get; set; }
    internal PartySupport? PartySupport { get; set; }
    internal Func<ulong, bool>? ExcludeEnemy { get; set; }
    internal bool TankInvulnerabilityReady => reserveTankInvulnerability != null && bound?.Invulnerability != null;

    private bool Excluded(ulong id) => id is not (0 or GameDefaultTarget) && ExcludeEnemy?.Invoke(id) == true;

    private ulong CurrentLock(bool manualPriority)
    {
        var id = manualPriority ? lockedId() : 0;
        return Excluded(id) ? 0 : id;
    }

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

                if (assembly.GetName().Name != "BossMod" && !BossTargetPriorityAdapter.KnownModule(assembly))
                {
                    unverifiedLoaded = true;
                    continue;
                }

                Install(Bindings.Create(assembly));
                log.Information("BossMod 自动施放对象协调已就绪，验证方式 {Mode}。",
                    BossTargetPriorityAdapter.KnownModule(assembly) ? "已测版本" : "方法指纹");
                return problem;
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

        void Apply(MethodInfo method, string callbackName, bool transpiler = false)
        {
            const BindingFlags callbackFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var callback = typeof(BossRotationTargetAdapter).GetMethod(callbackName, callbackFlags)!;
            var handler = Activator.CreateInstance(methodType, callback);
            installed.Add((method, callback));
            patch.Invoke(harmony, [method, transpiler ? null : handler, null, transpiler ? handler : null, null]);
        }

        try
        {
            // Copying the manager's generic List<Preset> calls into a Harmony replacement
            // can bind them to the previous BossMod load context after a hot update.
            // Leave that method intact. Wrap only the live tick's call, never replay managers.
            var tick = binding.Assembly.GetType("BossMod.Services.TickService", throwOnError: true)!
                .GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes);
            if (tick?.ReturnType != typeof(void) || tick.GetMethodBody() == null)
                throw new InvalidOperationException("未找到 BossMod 的实时循环入口。");
            if (!BossTargetPriorityAdapter.KnownModule(binding.Assembly))
            {
                // The hard-target writer belongs to a separate adapter. A change there must not
                // disable an otherwise unchanged rotation, and vice versa.
                if (binding.Assembly.GetName().Name != "BossMod" ||
                    !PluginCompatibility.MatchesMethods(binding.Assembly, tick, binding.Update, binding.Push,
                        binding.Execute, binding.Find, binding.Resolve, binding.AutoQueue.GetMethod!, binding.Manual.GetMethod!))
                    throw new InvalidOperationException("BossMod 循环或技能队列接口变化，保留原循环。");
                if (binding.Invulnerability is { } optional &&
                    !PluginCompatibility.MatchesMethods(binding.Assembly, optional.FindBest))
                {
                    log.Warning("[辅助无敌] BossMod 技能筛选接口变化，本次不接管无敌技能。");
                    binding = binding with { Invulnerability = null };
                }
            }
            UpdateCalls.GetValue(binding.Update.DeclaringType!, CreateUpdateCall);
            Apply(tick, nameof(CreateTickTranspiler), transpiler: true);
            Apply(binding.Push, nameof(RouteProposal));
            Apply(binding.Execute, nameof(CheckExecution));
            bound = binding;
            if (reserveTankInvulnerability != null && binding.Invulnerability is { } invulnerability)
            {
                var firstOptionalPatch = installed.Count;
                try { Apply(invulnerability.FindBest, nameof(FilterReservedActions)); }
                catch (Exception error)
                {
                    bound = binding with { Invulnerability = null };
                    for (var index = installed.Count - 1; index >= firstOptionalPatch; index--)
                        RemovePatchAt(index);
                    log.Warning(error, "[辅助无敌] BossMod 自动无敌保留暂不可用。");
                }
            }
            Volatile.Write(ref activeAdapter, this);
        }
        catch
        {
            RemovePatches();
            throw;
        }
    }

    private static Action<object, float, bool, bool> CreateUpdateCall(Type manager)
    {
        var update = manager.GetMethod("Update", [typeof(float), typeof(bool), typeof(bool)]);
        if (manager.FullName != "BossMod.Autorotation.RotationModuleManager" ||
            update?.ReturnType != typeof(void) || update.IsStatic || update.DeclaringType != manager)
            throw new InvalidOperationException("BossMod 循环入口签名已变化。");
        var factory = typeof(BossRotationTargetAdapter).GetMethod(nameof(BindUpdate),
            BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(manager);
        return (Action<object, float, bool, bool>)factory.Invoke(null, [update])!;
    }

    private static Action<object, float, bool, bool> BindUpdate<T>(MethodInfo method) where T : class
    {
        var original = method.CreateDelegate<Action<T, float, bool, bool>>();
        return (manager, delay, moving, recorder) => original((T)manager, delay, moving, recorder);
    }

    private static DynamicMethod CreateTickTranspiler(MethodBase original)
    {
        var instruction = BossTargetPriorityAdapter.LoadVerifiedHarmony().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("RouteBossRotationTick", sequence, [sequence],
            typeof(BossRotationTargetAdapter).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldtoken, original.DeclaringType!);
        il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
        il.Emit(OpCodes.Call, typeof(BossRotationTargetAdapter).GetMethod(nameof(RewriteTick),
            BindingFlags.NonPublic | BindingFlags.Static)!);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable RewriteTick(IEnumerable instructions, Type tick)
    {
        var manager = tick.Assembly.GetType("BossMod.Autorotation.RotationModuleManager", true)!;
        var update = manager.GetMethod("Update", [typeof(float), typeof(bool), typeof(bool)])!;
        var wrapper = typeof(BossRotationTargetAdapter).GetMethod(nameof(RunRotation),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var type = instructions.GetType().GetGenericArguments().Single();
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var code = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var count = 0;
        foreach (var item in instructions)
        {
            code.Add(item);
            if (!Equals(opcode.GetValue(item), OpCodes.Callvirt) || !Equals(operand.GetValue(item), update))
                continue;
            opcode.SetValue(item, OpCodes.Call);
            operand.SetValue(item, wrapper);
            count++;
        }
        if (count != 1)
            throw new InvalidOperationException($"BossMod 实时循环入口应有一处调用，实际找到 {count} 处。");
        return code;
    }

    private static void RunRotation(object instance, float delay, bool moving, bool dutyRecorder)
    {
        var type = instance.GetType();
        var original = UpdateCalls.GetValue(type, CreateUpdateCall);
        var owner = Volatile.Read(ref activeAdapter);
        if (dutyRecorder || owner?.bound is not { } binding || binding.Update.DeclaringType != type)
        {
            original(instance, delay, moving, dutyRecorder);
            return;
        }
        owner.Emergency?.ReadBoss(instance, binding);
        RotationScope? state = null;
        try
        {
            if (BeginRotation(instance, out state))
            {
                if (owner.Positionals is { Enabled: true } module)
                    module.Apply(instance, binding);
                if (owner.AreaPosition is { Enabled: true } area)
                    area.Apply(instance, binding);
                original(instance, delay, moving, dutyRecorder);
            }
        }
        finally { EndRotation(state); }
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
            var locked = owner.CurrentLock(manualPriority);
            if (combatAssistance && owner.ShouldPause(locked, binding, hints))
                return false;

            var actors = binding.Actors.GetValue(binding.World.GetValue(__instance))!;
            var queue = binding.HintQueue.GetValue(hints)!;
            var previous = binding.ForcedTarget.GetValue(hints);
            var partyTarget = locked != 0 && owner.PartySupport?.Active(locked) == true ? locked : 0;
            var excludedHint = previous != null && owner.Excluded((ulong)binding.InstanceId.GetValue(previous)!);
            object? substitute = excludedHint ? null : previous;
            if (locked != 0 && partyTarget == 0)
            {
                var target = binding.Find.Invoke(actors, [locked]);
                if (binding.IsValidEnemy(target))
                    substitute = target;
            }
            else if (manualPriority || excludedHint || (previous == null && binding.Player.GetValue(__instance) is { } player &&
                owner.Excluded((ulong)binding.TargetId.GetValue(player)!)))
                substitute = AutomaticTarget(binding, __instance, substitute, partyTarget != 0) ?? substitute;

            __state = new RotationScope(owner, binding, rotation, actors, hints, queue, previous, substitute, partyTarget);
            rotation = __state;
            if (!ReferenceEquals(previous, substitute))
                binding.ForcedTarget.SetValue(hints, substitute);
        }
        catch (Exception error) { owner.Report(error); }
        return true;
    }

    // During this rotation tick the party member remains the game's target. Only BossMod's
    // offensive recommendation needs the same temporary enemy as an empty selection.
    private static object? AutomaticTarget(Bindings binding, object manager, object? previous, bool supporting)
    {
        if (previous != null && (!supporting || binding.IsValidEnemy(previous)))
            return null;
        var owner = Volatile.Read(ref activeAdapter);
        if (binding.Player.GetValue(manager) is not { } player || binding.InCombat.GetValue(player) is not true ||
            (!supporting && binding.TargetId.GetValue(player) is ulong id && id is not (0 or GameDefaultTarget) &&
                owner?.Excluded(id) != true))
            return null;
        var candidate = binding.Resolve.Invoke(manager, [binding.HighestPriority, binding.Nearest]);
        if (candidate == null || owner?.Excluded((ulong)binding.InstanceId.GetValue(candidate)!) != true)
            return binding.IsValidEnemy(candidate) ? candidate : null;

        // BossMod normalizes this list in descending priority. Never edit its shared hints.
        foreach (var other in binding.PotentialEnemies(binding.Hints.GetValue(manager)!, alternativesOnly: true))
            if (!owner.Excluded(other.Id))
                return other.Actor;
        return null;
    }

    private static void EndRotation(RotationScope? __state)
    {
        if (__state == null)
            return;
        rotation = __state.Previous;
        try
        {
            if (!ReferenceEquals(__state.OriginalTarget, __state.Substitute) &&
                ReferenceEquals(__state.Binding.ForcedTarget.GetValue(__state.Hints), __state.Substitute))
                __state.Binding.ForcedTarget.SetValue(__state.Hints, __state.OriginalTarget);
        }
        catch (Exception error) { __state.Owner.Report(error); }
    }

    private static bool RouteProposal(object __instance, object[] __args)
    {
        var proposalOwner = Volatile.Read(ref activeAdapter);
        if (__args[9] is false && proposalOwner?.bound is { } proposalBinding &&
            proposalOwner.RejectReservedProposal(proposalBinding, __args[0]))
            return false;
        if (rotation is not { } scope || !ReferenceEquals(__instance, scope.Queue) || __args[9] is true)
            return true;

        try
        {
            var binding = scope.Binding;
            if (!binding.TrySpellId(__args[0], out var actionId))
                return true;

            var owner = scope.Owner;
            var locked = owner.CurrentLock(owner.active());
            var supporting = locked != 0 && locked == scope.PartyTarget;
            var fixedTarget = locked != 0 && !supporting;
            var requested = __args[1] is { } target ? (ulong)binding.InstanceId.GetValue(target)! : GameDefaultTarget;
            var routed = locked != 0 ? owner.Route(actionId, requested, (Vector3)__args[7]) : requested;
            if (supporting && routed == BlockedTarget)
                return false;
            if (owner.combatAssistanceEnabled?.Invoke() == true &&
                owner.routeAutomaticAttack is { } routeAttack)
            {
                var observed = routed == BlockedTarget && fixedTarget ? locked : routed;
                var checkedTarget = routeAttack(actionId, observed,
                    fixedTarget ? [] : binding.PotentialTargetIds(scope.Hints, alternativesOnly: true));
                if (routed != BlockedTarget)
                    routed = fixedTarget && checkedTarget != routed ? BlockedTarget : checkedTarget;
            }

            if (routed == BlockedTarget)
                return false;
            if (supporting && routed == locked && owner.PartySupport?.Prioritize(actionId, routed) == true)
                __args[2] = SupportPriority((float)__args[2], (float)__args[4]);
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

    // FinishActionGather discards any positive delay. Keep delayed/disabled proposals and
    // higher priorities intact, including manual oGCDs (4001) and manual GCDs (4999).
    private static float SupportPriority(float priority, float delay) =>
        priority is >= 0f and < 4000f && delay <= 0f ? 4000f : priority;

    private bool RejectReservedProposal(Bindings binding, object action)
    {
        try
        {
            return binding.Invulnerability != null && reserveTankInvulnerability?.Invoke() == true &&
                IsReservedAction(binding, action);
        }
        catch (Exception error) { Report(error); return false; }
    }

    private static void FilterReservedActions(object __instance)
    {
        var owner = Volatile.Read(ref activeAdapter);
        if (owner?.bound is not { Invulnerability: { } invulnerability } binding)
            return;

        try
        {
            if (owner.reserveTankInvulnerability?.Invoke() != true ||
                invulnerability.Entries.GetValue(__instance) is not IList entries)
                return;

            // Account for entries gathered before the reservation toggle changed.
            for (var index = entries.Count - 1; index >= 0; index--)
                if (entries[index] is { } entry && binding.Manual.GetValue(entry) is false &&
                    invulnerability.Action.GetValue(entry) is { } action && owner.IsReservedAction(binding, action))
                    entries.RemoveAt(index);
        }
        catch (Exception error) { owner.Report(error); }
    }

    private static bool CheckExecution(object __instance, object __0, ulong __1, Vector3 __2)
    {
        var owner = Volatile.Read(ref activeAdapter);
        if (owner?.bound is not { } binding)
            return true;

        try
        {
            var locked = owner.CurrentLock(owner.active());
            var combatAssistance = owner.combatAssistanceEnabled?.Invoke() == true;
            var reserve = binding.Invulnerability != null && owner.reserveTankInvulnerability?.Invoke() == true;
            if (owner.delayAction == null && locked == 0 && !combatAssistance && !reserve)
                return true;

            // Manual entries use this same method. Their explicit queue marker is authoritative.
            if (binding.AutoQueue.GetValue(__instance) is not { } entry ||
                binding.Manual.GetValue(entry) is not false)
                return true;

            if (reserve && binding.Invulnerability is { } invulnerability &&
                Equals(invulnerability.Action.GetValue(entry), __0) &&
                (invulnerability.Target.GetValue(entry) is { } target
                    ? Equals(binding.InstanceId.GetValue(target), __1) : __1 == GameDefaultTarget) &&
                owner.IsReservedAction(binding, __0))
                return false;

            // A proposal gathered before the pause can still be in AutoQueue.
            if (combatAssistance && owner.ShouldPause(locked, binding, binding.ExecutionHints?.GetValue(__instance)))
                return false;
            if (!binding.TrySpellId(__0, out var actionId))
                return true;

            if (owner.delayAction?.Invoke(actionId) == true)
                return false;

            var routeAttack = combatAssistance ? owner.routeAutomaticAttack : null;
            // BossMod already checked the requested target for this entry. Do not replace it here.
            if ((locked != 0 && owner.Route(actionId, __1, __2) != __1) ||
                (routeAttack != null && routeAttack(actionId, __1, []) != __1))
                return false;
            return locked == 0 || owner.PartySupport?.BeforeBossAttack(actionId, __1) != true;
        }
        catch (Exception error)
        {
            owner.Report(error);
            return true;
        }
    }

    private bool IsReservedAction(Bindings binding, object action)
    {
        if (!binding.TrySpellId(action, out var actionId) || !TankInvulnerability.IsTankInvulnerability(actionId))
            return false;
        var now = Environment.TickCount64;
        if (now >= nextReservationLog)
        {
            nextReservationLog = now + 10_000;
            log.Information($"[辅助无敌] 已拦截 BossMod 自动技能 #{actionId}。");
        }
        return true;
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
            RemovePatchAt(index);
        installed.Clear();
        harmony = null;
        unpatch = null;
    }

    private void RemovePatchAt(int index)
    {
        var (target, callback) = installed[index];
        try
        {
            unpatch!.Invoke(harmony, [target, callback]);
            installed.RemoveAt(index);
        }
        catch (Exception error) { Report(error); }
    }

    public void Dispose() => RemovePatches();

    private sealed record RotationScope(BossRotationTargetAdapter Owner, Bindings Binding, RotationScope? Previous,
        object Actors, object Hints, object Queue, object? OriginalTarget, object? Substitute, ulong PartyTarget);

    internal sealed record PotentialTargetBindings(FieldInfo List, FieldInfo Actor, PropertyInfo Priority)
    {
        internal static PotentialTargetBindings? Create(Type hints)
        {
            var enemy = hints.GetNestedType("Enemy");
            return hints.GetField("PotentialTargets") is { } list && enemy?.GetField("Actor") is { } actor &&
                enemy.GetProperty("Priority") is { } priority ? new(list, actor, priority) : null;
        }
    }

    internal sealed record InvulnerabilityBindings(MethodInfo FindBest, FieldInfo Entries, PropertyInfo Action,
        PropertyInfo Target)
    {
        internal static InvulnerabilityBindings? Create(Type queue, Type entry, Type action, Type actor, Type world,
            Type cooldown, Type hints)
        {
            var findBest = queue.GetMethod("FindBest", [world, actor, typeof(ReadOnlySpan<>).MakeGenericType(cooldown),
                typeof(float), hints, typeof(float), typeof(bool)]);
            var entries = queue.GetField("Entries");
            var entryAction = entry.GetProperty("Action");
            var entryTarget = entry.GetProperty("Target");
            return findBest?.ReturnType == entry && entries?.FieldType == typeof(List<>).MakeGenericType(entry) &&
                entryAction?.PropertyType == action && entryTarget?.PropertyType == actor
                ? new(findBest, entries, entryAction, entryTarget) : null;
        }
    }

    internal sealed record Bindings(Assembly Assembly, MethodInfo Update, MethodInfo Push, MethodInfo Execute,
        MethodInfo Find, MethodInfo Resolve, FieldInfo Hints, FieldInfo HintQueue, FieldInfo ForcedTarget,
        FieldInfo Actors, FieldInfo InstanceId, FieldInfo InCombat, FieldInfo TargetId, FieldInfo Targetable,
        FieldInfo IsDead, FieldInfo IsDestroyed, FieldInfo IsAlly, PropertyInfo World, PropertyInfo Player,
        PropertyInfo AutoQueue, PropertyInfo Manual, PropertyInfo ActionRaw, object HighestPriority, int Nearest,
        PotentialTargetBindings? PotentialTargets, FieldInfo? ExecutionHints, InvulnerabilityBindings? Invulnerability)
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
            var world = Type("WorldState");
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
                world.GetField("Actors")!, actor.GetField("InstanceID")!, actor.GetField("InCombat")!,
                actor.GetField("TargetID")!, actor.GetField("IsTargetable")!, actor.GetField("IsDead")!,
                actor.GetField("IsDestroyed")!, actor.GetField("IsAlly")!, manager.GetProperty("WorldState")!,
                manager.GetProperty("Player")!, actionManager.GetProperty("AutoQueue")!, entry.GetProperty("Manual")!,
                action.GetProperty("Raw")!, Enum.Parse(strategy, "EnemyWithHighestPriority"),
                Convert.ToInt32(Enum.Parse(enemySelection, "Closest")), PotentialTargetBindings.Create(hints),
                executionHints?.FieldType == hints ? executionHints : null,
                !BossTargetPriorityAdapter.LegacyModule(assembly) && assembly.GetType("BossMod.Cooldown") is { } cooldown
                    ? InvulnerabilityBindings.Create(queue, entry, action, actor, world, cooldown, hints) : null);
            if (!BossTargetPriorityAdapter.LegacyModule(assembly) &&
                (binding.Update?.ReturnType != typeof(void) || binding.Update.IsStatic ||
                 binding.Update.DeclaringType != manager || !Matches(binding.Push, typeof(void), 36) ||
                 !Matches(binding.Execute, typeof(bool), 376) || binding.ExecutionHints == null ||
                 binding.PotentialTargets == null || binding.Manual?.PropertyType != typeof(bool) ||
                 binding.AutoQueue?.PropertyType != entry))
                throw new InvalidOperationException("BossMod 的自动施放队列与已验证的结构不一致。");
            if (!BossTargetPriorityAdapter.KnownModule(assembly) &&
                (binding.Hints?.FieldType != hints || binding.HintQueue?.FieldType != queue ||
                 binding.ForcedTarget?.FieldType != actor || binding.ForcedTarget.IsInitOnly ||
                 binding.Actors?.FieldType != Type("ActorState") || binding.InstanceId?.FieldType != typeof(ulong) ||
                 binding.TargetId?.FieldType != typeof(ulong) || binding.InCombat?.FieldType != typeof(bool) ||
                 binding.Targetable?.FieldType != typeof(bool) || binding.IsDead?.FieldType != typeof(bool) ||
                 binding.IsDestroyed?.FieldType != typeof(bool) || binding.IsAlly?.FieldType != typeof(bool) ||
                 binding.World?.PropertyType != world || binding.Player?.PropertyType != actor ||
                 binding.ActionRaw?.PropertyType != typeof(uint)))
                throw new InvalidOperationException("BossMod 目标或技能字段变化，本次不接管自动施放。");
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

        internal IEnumerable<ulong> PotentialTargetIds(object hints, bool alternativesOnly) =>
            PotentialEnemies(hints, alternativesOnly).Select(enemy => enemy.Id);

        internal IEnumerable<(ulong Id, object Actor)> PotentialEnemies(object hints, bool alternativesOnly)
        {
            if (PotentialTargets is not { } binding || binding.List.GetValue(hints) is not IEnumerable candidates)
                yield break;

            foreach (var candidate in candidates)
            {
                if (candidate == null || (alternativesOnly && binding.Priority.GetValue(candidate) is not (int and >= 0)) ||
                    binding.Actor.GetValue(candidate) is not { } actor || !IsValidEnemy(actor) ||
                    InstanceId.GetValue(actor) is not ulong id || id is 0 or GameDefaultTarget)
                    continue;
                yield return (id, actor);
            }
        }
    }
}
