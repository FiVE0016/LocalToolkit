using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class TankBusterHintTests
{
    internal static void Run(Assembly boss, Assembly toolkit, Action<bool, string> check)
    {
        if (boss.GetName().Version is not { Major: 7, Minor: 5, Build: 8, Revision: 26 or 29 }) return;
        Type B(string name) => boss.GetType("BossMod." + name, true)!;
        object Blank(string name) => RuntimeHelpers.GetUninitializedObject(B(name));
        static void Set(object obj, string key, object value) =>
            obj.GetType().GetField(key, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(obj, value);
        var binding = toolkit.GetType("LocalToolkit.BossRotationTargetAdapter+Bindings", true)!
            .GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [boss]);
        var reader = Activator.CreateInstance(toolkit.GetType("LocalToolkit.TankBusterHint", true)!)!;
        var read = reader.GetType().GetMethod("Read", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var manager = Blank("Autorotation.RotationModuleManager");
        var modules = Blank("BossModuleManager");
        var world = Blank("WorldState");
        var party = Blank("PartyState");
        var actors = Array.CreateInstance(B("Actor"), 64);
        var actor = Blank("Actor");
        var hints = Activator.CreateInstance(B("AIHints"))!;
        var predictions = (IList)hints.GetType().GetField("PredictedDamage")!.GetValue(hints)!;
        const uint id = 0x10000022;
        const long now = 7654321;
        const ulong bit = 1ul << 5;
        Set(manager, "Hints", hints);
        Set(manager, "Bossmods", modules);
        Set(manager, "PlayerSlot", 5);
        Set(modules, "WorldState", world);
        Set(world, "Party", party);
        Set(party, "_actors", actors);
        Set(actor, "InstanceID", (ulong)id);
        actors.SetValue(actor, 5);
        var time = new DateTime(2026, 12, 1, 17, 30, 0);
        void Advance(double ms) => Set(world, "Frame", Activator.CreateInstance(B("FrameState"),
            [time.AddMilliseconds(ms), 0ul, 0u, 0f, 0f, 1f])!);
        void Add(double ms, ulong mask = bit, int hits = 1, string type = "Tankbuster")
        {
            var targets = Activator.CreateInstance(B("BitMask"), [mask]);
            var damage = Enum.Parse(B("AIHints+PredictedDamageType"), type);
            predictions.Add(Activator.CreateInstance(B("AIHints+DamagePrediction"),
                [targets, time.AddMilliseconds(ms), damage, hits, default(DateTime)]));
        }
        long Read(uint player = id) => (long)read.Invoke(reader, [manager, binding, player, now])!;
        Advance(0);
        check(Read() == 0, "empty forecast");
        Add(-1); Add(0); Add(3000.1); Add(500, bit >> 1); Add(400, hits: 0); Add(300, hits: 2);
        foreach (var kind in new[] { "None", "Raidwide", "Shared" }) Add(100, type: kind);
        check(Read() == 0, "ignore expired, distant, other player, non-single and non-buster events");
        Add(3000);
        check(Read() == now + 3000, "inclusive three-second boundary");
        Add(2000); Add(500, mask: bit | 1); Add(700);
        var count = predictions.Count;
        check(Read() == now + 500 && predictions.Count == count, "earliest matching event, no list mutation");
        check(Read(id + 1) == 0 && Read(0) == 0 && Read(0xE0000000) == 0, "verify the local player");
        Set(actor, "InstanceID", (1ul << 32) | id);
        check(Read() == 0, "never truncate the actor ID");
        Set(actor, "InstanceID", (ulong)id);
        Advance(500);
        check(Read() == now + 200, "fresh world time each frame");
        Set(manager, "PlayerSlot", 63);
        check(Read() == 0, "empty player slot");
        actors.SetValue(actor, 63);
        check(Read() == 0, "slot change invalidates previous targets");
        Add(500.2, mask: 1ul << 63);
        check(Read() == now + 1, "high bit and submillisecond prediction");
        foreach (var slot in new[] { -1, 64 })
        {
            Set(manager, "PlayerSlot", slot);
            check(Read() == 0, "invalid prediction slot");
        }
    }
}
