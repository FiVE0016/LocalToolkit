using System.Reflection;

internal static unsafe partial class Program
{
    static void TestAutoGearset()
    {
        TestGearsetSync();
        var moduleType = kit.GetType("LocalToolkit.AutoGearsetModule", true)!;
        var module = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(moduleType);
        var change = moduleType.GetMethod("RecordSwitch", B)!.CreateDelegate<Action<int, int>>(module);
        object? Pending() => Read(module, "pending");
        change(0, 3);
        Check(Pending() == null, "startup does not queue an unarmed gearset write");
        moduleType.GetField("armed", B)!.SetValue(module, true);
        change(0, 0);
        var first = Pending()!;
        Check(Read(first, "Index") is 0, "first gearset is valid");
        change(0, 99);
        Check(!ReferenceEquals(first, Pending()) && Read(Pending()!, "Index") is 99,
            "rapid changes retain only the newest successful switch");
        change(-1, 5);
        Check(Pending() == null, "a failed switch cancels any older update");
        change(0, 100);
        Check(Pending() == null, "invalid gearset not queued");
        moduleType.GetField("disposed", B)!.SetValue(module, true);
        change(0, 5);
        Check(Pending() == null, "no new request on unload");

        var type = kit.GetType("LocalToolkit.AutoGearsetPlan", true)!;
        object Plan(uint[] worn, uint[] levels) => type.GetConstructors(B).Single().Invoke([worn, levels]);
        static bool Offer(object plan, int slot, uint chest, int source, uint id, uint level, bool unique = false) =>
            (bool)plan.GetType().GetMethod("Consider", B)!.Invoke(plan, [slot, chest, source, id, level, unique])!;
        static int Next(object plan, uint[] live, uint[] registered) =>
            (int)plan.GetType().GetMethod("Next", B)!.Invoke(plan, [live, registered])!;

        uint[] before = [100, 101, 102, 103, 0, 0, 106, 107, 108, 109, 110, 111, 112, 113];
        uint[] levels = [720, 720, 720, 720, 0, 0, 720, 720, 720, 720, 720, 690, 700, 1];
        var live = (uint[])before.Clone();
        var plan = Plan(before, levels);
        var expected = (uint[])Read(plan, "Expected")!;
        var target = (uint[])Read(plan, "Target")!;
        Check(Next(plan, live, before) == -1, "fully equipped set needs no replacements");
        foreach (var container in new uint[] { 0, 1, 2, 3, 1000, 3200, 3500, 11000 })
            Check(!Offer(plan, 2, container, 2, 202, 999), "head gear restricted to head armoury chest");
        Check(!Offer(plan, 5, 3204, 0, 105, 999) && !Offer(plan, 13, 3400, 1, 213, 999),
            "retired belt and current job stone are untouched");
        Check(!Offer(plan, 0, 3500, 0, 200, 710) && !Offer(plan, 0, 3500, 0, 200, 720),
            "skip downgrades and ties");
        Check(Offer(plan, 0, 3500, 0, 1_000_100, 720) && !Offer(plan, 0, 3500, 1, 200, 720),
            "prefer HQ, including slot zero, at equal item level");
        Check(Offer(plan, 4, 3203, 3, 204, 700), "equip an empty slot");
        Check(Offer(plan, 12, 3300, 0, 212, 730, true) && target[11] == 212 && target[12] == 112,
            "upgrade the weaker ring irrespective of left/right order");
        Check(!Offer(plan, 11, 3300, 1, 1_000_212, 730, true) &&
            !Offer(plan, 12, 3300, 0, 212, 730), "never reuse a source or duplicate a unique ring");
        Check(Offer(plan, 11, 3300, 1, 211, 720) && target[12] == 211, "second compatible ring");
        Check(Next(plan, live, before) == 0, "main hand first");
        foreach (var slot in new[] { 0, 4, 11, 12 })
        {
            Check(Next(plan, live, before) == slot, "one destination at a time");
            expected[slot] = target[slot];
            Check(Next(plan, live, before) == -2, "unconfirmed inventory changes cannot be saved");
            live[slot] = target[slot];
        }
        Check(Next(plan, live, before) == -1 && live.SequenceEqual(target) && before[0] == 100,
            "the complete new outfit is confirmed without editing the registered snapshot");
        live[8] = 308;
        Check(Next(plan, live, before) == -2, "concurrent manual edits cancel automatic updates");
        var missing = (uint[])before.Clone();
        missing[3] = 0;
        Check(Next(Plan(missing, levels), missing, before) == -2, "missing gear cannot clear a saved slot");
        var pair = Plan(before, levels);
        Check(Offer(pair, 11, 3300, 3, 300, 740) && Offer(pair, 12, 3300, 4, 300, 740),
            "two distinct copies of a non-unique ring are allowed");
    }
}
