using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

// Simulate only the data consumed by Apply. BossMod's plugin, services and live update never run.
internal sealed class BossGoalFixture
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const ulong PlayerId = 0x10000100, TargetId = 0x40000001;
    private readonly Assembly boss;
    private readonly object manager, config, player, target, hints, enemy, goal, rear, flank, bindings;
    private readonly IList presets, goals, enemies;
    private readonly MethodInfo apply;
    private readonly string submitted;
    private readonly Type normalMovement, goToPositional;

    private Type B(string name) => boss.GetType("BossMod." + name, true)!;
    private object Blank(string name) => RuntimeHelpers.GetUninitializedObject(B(name));
    private static FieldInfo Field(object owner, string name) => owner.GetType().GetField(name, Instance)
        ?? throw new MissingFieldException(owner.GetType().Name, name);
    private static object? Get(object owner, string name) => Field(owner, name).GetValue(owner);
    private static void Set(object owner, string name, object? value) => Field(owner, name).SetValue(owner, value);
    private static IList InitList(object owner, string name)
    {
        var list = (IList)Activator.CreateInstance(Field(owner, name).FieldType)!;
        Set(owner, name, list);
        return list;
    }

    internal BossGoalFixture(Assembly boss, Assembly rotations, Assembly toolkit)
    {
        this.boss = boss;
        Type K(string name) => toolkit.GetType("LocalToolkit." + name, true)!;
        Type Movement(string name) => rotations.GetType("BossMod.Autorotation.MiscAI." + name, true)!;
        normalMovement = Movement("NormalMovement");
        goToPositional = Movement("GoToPositional");
        bindings = K("BossRotationTargetAdapter+Bindings").GetMethod("Create", Static)!.Invoke(null, [boss])!;
        var goalType = K("BossPositionalGoal");
        goal = Activator.CreateInstance(goalType, Instance, null, [bindings], null)!;
        apply = goalType.GetMethod("Apply", Instance)!;
        submitted = (string)goalType.GetField("Submitted", Static)!.GetRawConstantValue()!;
        rear = Enum.Parse(K("MeleeSide"), "Rear");
        flank = Enum.Parse(K("MeleeSide"), "Flank");

        // Manager.Player resolves through Bossmods.WorldState.Party[PlayerSlot].
        manager = Blank("Autorotation.RotationModuleManager");
        config = Blank("AI.AIConfig");
        Set(config, "Enabled", true);
        Set(manager, "_aiConfig", config);
        presets = InitList(manager, "Presets");
        var modules = Blank("BossModuleManager");
        var world = Blank("WorldState");
        var party = Blank("PartyState");
        var members = Array.CreateInstance(B("Actor"), 64);
        player = Blank("Actor");
        Set(player, "InstanceID", PlayerId);
        Set(player, "TargetID", TargetId);
        Set(player, "InCombat", true);
        InitList(player, "PendingKnockbacks");
        members.SetValue(player, 0);
        Set(party, "_actors", members);
        Set(world, "Party", party);
        Set(world, "Actors", Blank("ActorState"));
        Set(modules, "WorldState", world);
        Set(manager, "Bossmods", modules);

        // AIHints and ActionQueue query configuration on initialization. Give the offline
        // assembly synthetic nodes, never a path to a real config or a live service.
        var root = Blank("ConfigRoot");
        var nodes = (IDictionary)Activator.CreateInstance(Field(root, "_nodes").FieldType)!;
        foreach (var name in new[] { "AIHintsConfig", "ActionTweaksConfig" })
            nodes.Add(B(name), Activator.CreateInstance(B("ConfigRoot+LazyNode"), [Blank(name), null]));
        Set(root, "_nodes", nodes);
        B("Service").GetField("Config", Static)!.SetValue(null, root);
        hints = Activator.CreateInstance(B("AIHints"))!;
        Set(manager, "Hints", hints);
        goals = (IList)Get(hints, "GoalZones")!;
        enemies = (IList)Get(hints, "PotentialTargets")!;
        target = Blank("Actor");
        Set(target, "InstanceID", TargetId);
        Set(target, "IsTargetable", true);
        Set(target, "HitboxRadius", 1f);
        enemy = Activator.CreateInstance(B("AIHints+Enemy"), [target, 0, false, "offline"])!;
        enemies.Add(enemy);
        ((Array)Get(hints, "Enemies")!).SetValue(enemy, 0);
    }

    private object AddPreset(string name, Type type)
    {
        var preset = Activator.CreateInstance(B("Autorotation.Preset"), [name])!;
        var module = Activator.CreateInstance(B("Autorotation.Preset+ModuleSettings"), [type, null, null])!;
        ((IList)Get(preset, "Modules")!).Add(module);
        presets.Add(preset);
        return module;
    }

    private float Score(float x, float z)
    {
        var tuple = (ITuple)goals[0]!;
        var fn = tuple[0]!;
        // 7.5.8.24 uses a direct delegate. 7.5.8.25 wraps it in GoalFn.
        var call = fn as Delegate ?? (Delegate)fn.GetType().GetProperty("Call")!.GetValue(fn)!;
        var point = Activator.CreateInstance(B("WVec"), [x, z]);
        return ((Vector<float>)call.DynamicInvoke(point)!)[0];
    }

    private static Action Snapshot(object owner, string field)
    {
        var items = (IList)Get(owner, field)!;
        var before = items.Cast<object>().ToArray();
        return () =>
        {
            if (!ReferenceEquals(items, Get(owner, field)) || !before.SequenceEqual(items.Cast<object>()))
                throw new InvalidOperationException($"Unexpected change in {field}");
        };
    }

    private void VerifyProposal(Action<bool, string> check, string label, bool expect, Func<string> propose)
    {
        var unchanged = new List<Action>
        {
            Snapshot(manager, "Presets"), Snapshot(hints, "PotentialTargets"),
            Snapshot(hints, "ForbiddenZones"), Snapshot(Get(hints, "ActionsToExecute")!, "Entries")
        };
        foreach (var preset in presets)
        {
            var modules = (IList)Get(preset!, "Modules")!;
            var name = Get(preset!, "Name");
            unchanged.Add(() => check(Equals(name, Get(preset!, "Name")), label + " preset name"));
            unchanged.Add(Snapshot(preset!, "Modules"));
            foreach (var module in modules)
            {
                unchanged.Add(Snapshot(module!, "SerializedSettings"));
                unchanged.Add(Snapshot(module!, "TransientSettings"));
            }
        }

        var original = goals.Cast<object>().ToArray();
        var hardTarget = Get(player, "TargetID");
        var forcedTarget = Get(hints, "ForcedTarget");
        var forcedMovement = Get(hints, "ForcedMovement");
        var recommendation = Get(hints, "RecommendedPositional");
        var reason = propose();
        check((reason == submitted) == expect && !string.IsNullOrEmpty(reason), $"{label}, got {reason}");
        check(goals.Count == original.Length + (expect ? 1 : 0) &&
            goals.Cast<object>().Take(original.Length).SequenceEqual(original), label + " goal count and ownership");
        if (expect && boss.GetName().Version == new Version(7, 5, 8, 29))
            check(goals[original.Length] is ITuple { Length: 2 } entry && entry[1] is string[] { Length: 0 },
                label + " native goal annotations");
        check(ReferenceEquals(presets, Get(manager, "Presets")) &&
            ReferenceEquals(goals, Get(hints, "GoalZones")) &&
            Equals(hardTarget, Get(player, "TargetID")) &&
            ReferenceEquals(forcedTarget, Get(hints, "ForcedTarget")) &&
            Equals(forcedMovement, Get(hints, "ForcedMovement")) &&
            Equals(recommendation, Get(hints, "RecommendedPositional")), label + " no side effects");
        foreach (var verify in unchanged) verify();
    }

    private void CheckPartySupport(Action<bool, string> check)
    {
        var adapter = bindings.GetType().DeclaringType!;
        var automatic = adapter.GetMethod("AutomaticTarget", Static)!;
        object? Select(bool supporting, object? forced = null) =>
            automatic.Invoke(null, [bindings, manager, forced, supporting]);
        const ulong partyId = PlayerId + 1;
        var ally = Blank("Actor");
        Set(ally, "InstanceID", partyId);
        Set(ally, "IsAlly", true);
        Set(ally, "IsTargetable", true);
        Set(player, "TargetID", partyId);
        check(Select(false) == null, "a selected ally does not enable attacks by default");
        check(ReferenceEquals(Select(true), target) && Equals(Get(player, "TargetID"), partyId),
            "the support rotation uses a priority enemy without changing the party selection");
        check(ReferenceEquals(Select(true, ally), target), "a friendly hint can yield to the temporary enemy");
        check(Select(true, target) == null, "preserve an existing BossMod enemy hint");
        Set(player, "InCombat", false);
        check(Select(true) == null, "selecting a party member does not initiate combat");
        Set(player, "InCombat", true);
        Set(target, "IsDead", true);
        check(Select(true) == null, "dead enemy rejected during party support");
        Set(target, "IsDead", false);
        Set(enemy, "_priority", -1);
        check(Select(true) == null, "excluded enemies cannot replace a selected ally");
        Set(enemy, "_priority", 0);
        Set(player, "TargetID", 0UL);
        check(ReferenceEquals(Select(false), target), "empty selection still allows automatic targeting");
        Set(player, "TargetID", TargetId);

        var priority = adapter.GetMethod("SupportPriority", Static)!.CreateDelegate<Func<float, float, float>>();
        check(priority(2050, 0) == 4000, "ready party support precedes ordinary attacks");
        check(priority(2050, .01f) == 2050, "delayed party support does not displace a ready attack");
        foreach (var original in new float[] { -1, 4000, 4001, 4999, 5000, 9000 })
            check(priority(original, 0) == original, $"preserve disabled, high and manual priority {original}");
    }

    internal void Run(Action<bool, string> check)
    {
        CheckPartySupport(check);
        ulong Candidate() => (ulong)goal.GetType().GetMethod("SoloCandidate", Instance)!.Invoke(goal, [manager])!;
        string SoloStatus() => (string)goal.GetType().GetProperty("SoloStatus", Instance)!.GetValue(goal)!;
        void Attempt(string label, bool expect, object? side = null, bool duty = false, float cushion = .5f, bool solo = false) =>
            VerifyProposal(check, label, expect, () =>
                (string)apply.Invoke(goal, [manager, PlayerId, TargetId, side ?? rear, cushion, duty, solo])!);

        var movement = AddPreset("Test movement", normalMovement);
        foreach (var name in new[] { "SerializedSettings", "TransientSettings" })
            ((IList)Get(movement, name)!).Add(Activator.CreateInstance(B("Autorotation.Preset+ModuleSetting")));
        // Keep unrelated action requests and forbidden zones in the fixture. The
        // preference must not replace the rotation's inputs or movement constraints.
        var queued = (IList)Get(Get(hints, "ActionsToExecute")!, "Entries")!;
        var forbidden = (IList)Get(hints, "ForbiddenZones")!;
        queued.Add(Activator.CreateInstance(queued.GetType().GenericTypeArguments[0]));
        forbidden.Add(Activator.CreateInstance(forbidden.GetType().GenericTypeArguments[0]));
        Attempt("rear", true);
        check(Score(0, -3) > Score(3, 0) && Score(0, -3) > Score(0, 3), "rear scores above flank and front");
        check(Score(0, -8) == 0, "no reward out of melee range");
        Attempt("existing goal", false, flank);
        hints.GetType().GetMethod("Clear")!.Invoke(hints, null);
        check(goals.Count == 0 && enemies.Count == 0, "BossMod clears previous tick goal");
        Attempt("no cached target on next tick", false);
        check(Candidate() == 0 && SoloStatus().Contains("暂无可攻击"), "distinguish missing candidate from missing prediction");
        enemies.Add(enemy);
        ((Array)Get(hints, "Enemies")!).SetValue(enemy, 0);
        Attempt("flank", true, flank);
        check(Score(3, 0) == Score(-3, 0) && Score(3, 0) > Score(0, -3), "both flanks score above rear");
        goals.Clear();
        Attempt("no cushion", true, cushion: 0f);
        var edge = Score(1.8f, -2);
        goals.Clear();
        Attempt("with cushion", true, cushion: .5f);
        check(Score(1.8f, -2) < edge, "diagonal margin respects selected cushion");
        goals.Clear();
        Set(target, "PosRot", new Vector4(10, 0, 5, MathF.PI / 2));
        Attempt("rotated and offset target", true);
        check(Score(7, 5) > Score(10, 2) && Score(7, 5) > Score(13, 5), "rear follows target rotation and position");
        goals.Clear();
        Set(target, "PosRot", Vector4.Zero);
        var savedPreset = presets[0];
        presets[0] = manager.GetType().GetField("ForceDisable", Static)!.GetValue(null);
        Attempt("BossMod force disabled", false, duty: true);
        presets[0] = savedPreset;

        void Blocked(object owner, string field, object value, string label)
        {
            var previous = Get(owner, field);
            Set(owner, field, value);
            Attempt(label, false);
            Set(owner, field, previous);
        }
        Blocked(config, "Enabled", false, "AI disabled outside AutoDuty");
        Blocked(config, "ForbidMovement", true, "movement disabled");
        Blocked(player, "InstanceID", PlayerId + 1, "wrong player");
        Blocked(player, "InCombat", false, "stale battle state");
        Blocked(player, "TargetID", TargetId + 1, "different hard target");
        Blocked(hints, "ForcedTarget", player, "different forced target");
        foreach (var noTarget in new ulong[] { 0, 0xE0000000 })
        {
            Set(player, "TargetID", noTarget);
            check(Candidate() == TargetId, "unique available enemy with no target");
            Attempt("solo option disabled", false);
            Attempt("virtual target only", true, solo: true);
            check(Equals(Get(player, "TargetID"), noTarget), "do not change the hard target");
            goals.Clear();
            Set(hints, "ForcedTarget", player);
            check(Candidate() == 0, "virtual target yields to forced target");
            check(SoloStatus().Contains("一致"), "explain mismatched forced target");
            Attempt("forced target conflict", false, solo: true);
            Set(hints, "ForcedTarget", null);
            Set(hints, "WantClearTarget", true);
            check(Candidate() == 0, "no virtual target while clearing");
            Set(hints, "WantClearTarget", false);
            Set(target, "<Omnidirectional>k__BackingField", true);
            Attempt("no flank on omnidirectional enemy", false, solo: true);
            Set(target, "<Omnidirectional>k__BackingField", false);
        }
        Set(player, "TargetID", TargetId);
        Set(hints, "ForcedTarget", target);
        Attempt("agreed forced target", true);
        goals.Clear();
        Set(hints, "ForcedTarget", null);
        Blocked(hints, "ForcedMovement", Vector3.UnitX, "forced movement");
        Blocked(hints, "InteractWithTarget", target, "interaction");
        Blocked(hints, "WantJump", true, "jump");
        Blocked(hints, "WantClearTarget", true, "clear target");
        Blocked(target, "TargetID", PlayerId, "enemy attacking player");
        Set(target, "TargetID", PlayerId);
        Set(target, "NameID", 541u);
        Attempt("striking dummy exception", true);
        goals.Clear();
        Set(target, "TargetID", 0ul);
        Set(target, "NameID", 0u);
        Blocked(target, "IsTargetable", false, "untargetable");
        Blocked(target, "IsDead", true, "dead target");
        Blocked(target, "IsAlly", true, "friendly target");
        Blocked(target, "IsDestroyed", true, "destroyed target");
        Blocked(target, "<Omnidirectional>k__BackingField", true, "omnidirectional");
        Blocked(enemy, "_priority", -1, "enemy deprioritized");
        var special = Get(hints, "ImminentSpecialMode")!;
        Set(special, "Item1", Enum.ToObject(Field(special, "Item1").FieldType, 1));
        Blocked(hints, "ImminentSpecialMode", special, "special mechanic");
        var recommended = Get(hints, "RecommendedPositional")!;
        Set(recommended, "Item1", target);
        Blocked(hints, "RecommendedPositional", recommended, "existing positional request");
        foreach (var (owner, field) in new[] { (player, "PendingKnockbacks"), (hints, "ForbiddenDirections") })
        {
            var list = (IList)Get(owner, field)!;
            list.Add(Activator.CreateInstance(list.GetType().GenericTypeArguments[0]));
            Attempt(field, false);
            list.Clear();
        }

        var secondTarget = Blank("Actor");
        Set(secondTarget, "InstanceID", TargetId + 1);
        Set(secondTarget, "IsTargetable", true);
        var second = Activator.CreateInstance(B("AIHints+Enemy"), [secondTarget, 0, false, "other"])!;
        enemies.Add(second);
        check(Candidate() == 0, "no solo candidate with two enemies");
        check(SoloStatus().Contains("多个"), "explain ambiguous enemies");
        Attempt("another potential target", false);
        Set(second, "_priority", -1);
        check(Candidate() == TargetId, "unavailable enemy excluded from solo count");
        Attempt("other target excluded", true);
        goals.Clear();
        enemies.Remove(second);

        AddPreset("User positioning", goToPositional);
        Attempt("user positioning", false);
        Attempt("AutoDuty cannot override user preset", false, duty: true);
        presets.RemoveAt(1);
        var placeholder = AddPreset("AutoDuty Passive", goToPositional);
        Attempt("AutoDuty placeholder outside AutoDuty", false);
        Set(config, "Enabled", false);
        Attempt("AutoDuty passive empty track", true, duty: true);
        goals.Clear();
        Set(config, "ForbidMovement", true);
        Attempt("AutoDuty may not override movement lock", false, duty: true);
        Set(config, "ForbidMovement", false);
        foreach (var name in new[] { "SerializedSettings", "TransientSettings" })
        {
            var settings = (IList)Get(placeholder, name)!;
            settings.Add(Activator.CreateInstance(B("Autorotation.Preset+ModuleSetting")));
            Attempt("AutoDuty nonempty " + name, false, duty: true);
            settings.Clear();
        }

        presets.RemoveAt(1);
        Set(config, "Enabled", true);
        RunArea(check);
    }

    private void RunArea(Action<bool, string> check)
    {
        var applyArea = goal.GetType().GetMethod("ApplyArea", Instance)!;
        var indexed = (Array)Get(hints, "Enemies")!;
        (object Actor, object Enemy) AddEnemy(int slot, float x, int priority = 0)
        {
            var actor = Blank("Actor");
            Set(actor, "InstanceID", TargetId + (ulong)slot);
            Set(actor, "SpawnIndex", slot * 2);
            Set(actor, "IsTargetable", true);
            Set(actor, "InCombat", true);
            Set(actor, "HitboxRadius", .5f);
            Set(actor, "PosRot", new Vector4(x, 0, 0, 0));
            var candidate = Activator.CreateInstance(B("AIHints+Enemy"), [actor, priority, false, "area"])!;
            enemies.Add(candidate);
            indexed.SetValue(candidate, slot);
            return (actor, candidate);
        }

        void Area(string label, bool expect, int minimum = 3, int cast = 2, float radius = 5f, float width = 0f,
            Func<ulong, bool>? eligible = null, ulong targetId = TargetId, bool duty = false)
        {
            eligible ??= static _ => true;
            VerifyProposal(check, "AOE " + label, expect, () => (string)applyArea.Invoke(goal,
                [manager, PlayerId, targetId, duty, minimum, 3f, cast, radius, width, eligible])!);
        }

        void Blocked(object owner, string field, object value, string label)
        {
            var previous = Get(owner, field);
            Set(owner, field, value);
            Area(label, false);
            Set(owner, field, previous);
        }

        Set(player, "PosRot", new Vector4(-3, 0, 0, 0));
        Set(target, "InCombat", true);
        var (second, _) = AddEnemy(1, 2);
        var (third, thirdEnemy) = AddEnemy(2, 4);
        var queued = (IList)Get(Get(hints, "ActionsToExecute")!, "Entries")!;
        var forbidden = (IList)Get(hints, "ForbiddenZones")!;
        queued.Add(Activator.CreateInstance(queued.GetType().GenericTypeArguments[0]));
        forbidden.Add(Activator.CreateInstance(forbidden.GetType().GenericTypeArguments[0]));

        // All three fit at x=2. At x=-3 the last enemy is outside the circle.
        Area("circle", true);
        check(Score(2, 0) == 3 && Score(-3, 0) == 1 && Score(-20, 0) == 0,
            "AOE circle rewards three hits and falls back to single-target range below threshold");
        Area("does not replace an existing goal", false);
        goals.Clear();
        foreach (var (cast, width) in new[] { (3, 45f), (4, 1f) })
        {
            // Aim through the primary target along the row, then perpendicular to it.
            Area($"directional shape {cast}", true, cast: cast, radius: 8, width: width);
            check(Score(-2, 0) > Score(0, -2) && Score(-20, 0) == 0, $"AOE {cast} rewards the aligned angle");
            check(Score(-1, -3.5f) == (cast == 3 ? 3 : 1), $"AOE {cast} distinguishes cone from narrow line");
            goals.Clear();
        }
        Area("two-hit threshold", true, minimum: 2);
        check(Score(-3, 0) == 2 && Score(2, 0) == 3, "AOE coverage still improves above minimum");
        goals.Clear();
        Area("below minimum", false, minimum: 4);
        Area("minimum must describe multiple enemies", false, minimum: 1);
        Area("unrecognized shape", false, cast: 6);
        Area("undefined radius", false, radius: float.NaN);
        Area("missing cone angle", false, cast: 3);
        Area("missing line width", false, cast: 4);
        Area("missing primary", false, targetId: TargetId + 5);
        Area("primary rejected by game", false, eligible: id => id != TargetId);
        Area("engaged but ineligible secondary", false, minimum: 2, eligible: id => id != TargetId + 2);
        Blocked(third, "InCombat", false, "out-of-combat secondary");
        Blocked(third, "IsTargetable", false, "untargetable secondary");
        Blocked(thirdEnemy, "_priority", -1, "lower-priority enemy does not count toward threshold");
        Blocked(third, "PosRot", new Vector4(float.NaN, 0, 0, 0), "invalid enemy position");
        Blocked(second, "IsDead", true, "dead secondary");
        Blocked(target, "IsAlly", true, "invalid primary");
        Blocked(player, "InCombat", false, "inactive player");
        Blocked(config, "Enabled", false, "disabled movement");
        Blocked(config, "ForbidMovement", true, "movement lock");
        Blocked(hints, "ForcedMovement", Vector3.UnitZ, "forced movement");
        Blocked(hints, "WantClearTarget", true, "clear request");
        Blocked(hints, "ForcedTarget", second, "different forced target");
        var existing = Get(hints, "RecommendedPositional")!;
        Set(existing, "Item1", target);
        Blocked(hints, "RecommendedPositional", existing, "existing positional");
        foreach (var (owner, field) in new[] { (player, "PendingKnockbacks"), (hints, "ForbiddenDirections") })
        {
            var list = (IList)Get(owner, field)!;
            list.Add(Activator.CreateInstance(list.GetType().GenericTypeArguments[0]));
            Area(field, false);
            list.Clear();
        }
        foreach (var selected in new ulong[] { 0, 0xE0000000, TargetId + 1 })
        {
            Set(player, "TargetID", selected);
            Area("leave the game target alone", true);
            goals.Clear();
        }
        Set(player, "TargetID", TargetId);
        Set(hints, "ForcedTarget", target);
        Area("matching forced target", true);
        goals.Clear();
        Set(hints, "ForcedTarget", null);
        AddPreset("AutoDuty Passive", goToPositional);
        Area("empty AutoDuty track outside duty", false);
        Area("empty AutoDuty track during duty", true, duty: true);
        goals.Clear();
        presets.RemoveAt(1);

        // A fourth, forbidden enemy should veto a nearby pull even with three good targets.
        var (blocked, _) = AddEnemy(3, 3, -4);
        Area("forbidden bystander inside the group", false);
        Set(blocked, "PosRot", new Vector4(100, 0, 0, 0));
        Area("distant forbidden enemy", true);
        check(Score(2, 0) > Score(-3, 0), "AOE distant forbidden actor leaves coverage intact");
        hints.GetType().GetMethod("Clear")!.Invoke(hints, null);
        check(goals.Count == 0 && enemies.Count == 0 && Equals(Get(player, "TargetID"), TargetId),
            "AOE cleanup clears the one-frame preference and keeps the game target");
        Area("no cached group on next frame", false);
    }
}
