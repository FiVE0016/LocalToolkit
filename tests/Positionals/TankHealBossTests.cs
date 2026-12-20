using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

// Runs after BossGoalFixture has initialized the synthetic BossMod service config.
// No plugin is started, no hooks are installed, and no settings are read.
internal static class TankHealBossTests
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    internal static void Run(Assembly boss, Assembly rotations, Assembly toolkit, Action<bool, string> check)
    {
        var adapter = toolkit.GetType("LocalToolkit.TankHealBoss", true)!;
        var target = adapter.GetMethod("Target", Static)!.CreateDelegate<Func<Assembly, Assembly, MethodInfo?>>();
        check(target(boss, toolkit) == null && target(toolkit, rotations) == null, "reject unsupported healing DLLs");
        if (boss.GetName().Version is not { Major: 7, Minor: 5, Build: 8, Revision: 26 or 29 })
        {
            check(target(boss, rotations) == null, "unknown single-target healing module remains unsupported");
            return;
        }
        var original = target(boss, rotations)!;
        check(original is { Name: "HealLowest", IsPrivate: true }, "only HealerAI single-target selection");

        Type B(string name) => boss.GetType("BossMod." + name, true)!;
        object Blank(string name) => RuntimeHelpers.GetUninitializedObject(B(name));
        void Set(object obj, string name, object value) => obj.GetType().GetField(name, Instance)!.SetValue(obj, value);
        var manager = Blank("Autorotation.RotationModuleManager");
        var modules = Blank("BossModuleManager");
        var world = Blank("WorldState");
        var party = Blank("PartyState");
        var actors = Array.CreateInstance(B("Actor"), 64);
        var healer = RuntimeHelpers.GetUninitializedObject(original.DeclaringType!);
        var health = Blank("Autorotation.TrackPartyHealth");
        var stateType = B("Autorotation.TrackPartyHealth+PartyMemberState");
        var members = Array.CreateInstance(stateType, 64);
        var hints = Activator.CreateInstance(B("AIHints"))!;
        Set(healer, "Manager", manager);
        Set(healer, "Health", health);
        Set(health, "PartyMemberStates", members);
        Set(manager, "Hints", hints);
        Set(manager, "Bossmods", modules);
        Set(modules, "WorldState", world);
        Set(world, "Party", party);
        Set(party, "_actors", actors);
        const int tank = 3;
        const ulong tankId = 0x10000042;
        var actor = Blank("Actor");
        Set(actor, "InstanceID", tankId);
        void Job(int job) => Set(actor, "Class", Enum.ToObject(B("Class"), job));
        Job(21);
        var buffs = Array.CreateInstance(B("ActorStatus"), 60);
        Set(actor, "Statuses", buffs);
        actors.SetValue(actor, tank);
        var other = Blank("Actor");
        Set(other, "InstanceID", tankId + 1);
        actors.SetValue(other, 5);
        void Buff(int index, uint id, float left) =>
            buffs.SetValue(Activator.CreateInstance(B("ActorStatus"),
                [id, (ushort)0, DateTime.MinValue.AddSeconds(left), 0ul]), index);

        bool? hold = null;
        Func<ulong, bool?> policy = id => id == tankId ? hold : null;
        var readerType = adapter.GetNestedType("Reader", BindingFlags.NonPublic)!;
        var reader = Activator.CreateInstance(readerType, Instance, null, [original.DeclaringType, policy], null)!;
        var apply = readerType.GetMethod("Apply", Instance)!.CreateDelegate<Func<float, object, int, float>>(reader);
        var filter = adapter.GetMethod("Filter", Static)!.CreateDelegate<Func<float, object, int, float>>();
        check(apply(5, healer, tank) == 5, "disabled timing preserves native behavior");
        hold = true;
        Job(19);
        check(apply(0, healer, tank) == 0, "PLD remains under BossMod's own control");
        Job(32);
        check(apply(0, healer, tank) > 1.5f && apply(1, healer, tank) > 1.5f,
            "respect shorter lead time and DRK states BossMod does not normally exclude");
        check(apply(0, healer, 5) == 0 && apply(7, healer, 0) == 7, "continue selecting others, skip absent actor");
        check(filter(0, healer, tank) == 0, "unbound hook is inert");
        var doom = Activator.CreateInstance(stateType)!;
        Set(doom, "DoomRemaining", 4f);
        members.SetValue(doom, tank);
        check(apply(0, healer, tank) == 0, "Doom still eligible for healing");
        members.SetValue(Activator.CreateInstance(stateType), tank);

        hold = false;
        foreach (var id in new uint[] { 409, 810, 811, 3255, 1836 })
        {
            Job(id switch { 409 => 21, 1836 => 37, _ => 32 });
            Buff(0, id, 5);
            check(apply(5, healer, tank) == 0 && apply(1.5f, healer, tank) == 0,
                "release above the hardcoded threshold and at its boundary: " + id);
        }
        foreach (var id in new uint[] { 82, 1220, 2685, 2678, 3902 })
        {
            Buff(1, id, 3);
            check(apply(5, healer, tank) == 3, "overlapping native no-heal status " + id);
        }
        hints.GetType().GetMethod("SetNoHealDuration")!.Invoke(hints, [tank, DateTime.MinValue.AddSeconds(4)]);
        check(apply(5, healer, tank) == 4, "retain mechanic restrictions when lifting a longer invulnerability");

        var harmony = Assembly.Load("0Harmony");
        var inspect = harmony.GetType("HarmonyLib.PatchProcessor")!.GetMethod("GetCurrentInstructions",
            [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
        var input = inspect.Invoke(null, [original, 0, null])!;
        var before = ((IEnumerable)input).Cast<object>().ToArray();
        var patch = (DynamicMethod)adapter.GetMethod("CreatePatch", Static)!.Invoke(null, [original])!;
        var code = ((IEnumerable)patch.Invoke(null, [input])!).Cast<object>().ToArray();
        check(code.Length == before.Length + 6 && code.Where(before.Contains).SequenceEqual(before),
            "preserve original branches and target ordering");
        var operand = before[0].GetType().GetField("operand")!;
        var op = before[0].GetType().GetField("opcode")!;
        foreach (var (load, slot) in new[] { (32, 30), (105, 101) })
        {
            var pos = Array.IndexOf(code, before[load]);
            check(Equals(op.GetValue(code[pos + 1]), OpCodes.Ldarg_0) &&
                Equals(op.GetValue(code[pos + 2]), op.GetValue(before[slot])) &&
                Equals(operand.GetValue(code[pos + 2]), operand.GetValue(before[slot])) &&
                Equals(operand.GetValue(code[pos + 3]), filter.Method), "ordinary and babysit use their own party slot");
        }
    }
}
