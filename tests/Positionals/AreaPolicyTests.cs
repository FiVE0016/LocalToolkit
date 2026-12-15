using LocalToolkit;

internal static class AreaPolicyTests
{
    internal static void Run(Action<bool, string> check)
    {
        var hint = new AreaSample(500, 10, 101, 20, 25767, 11, 2);
        check(hint.Fresh(500, 10, 101, 20) && hint.Fresh(3500, 10, 101, 20), "AOE valid sample");
        check(!hint.Fresh(499, 10, 101, 20) && !hint.Fresh(3501, 10, 101, 20), "AOE invalid or stale time");
        check(!hint.Fresh(600, 11, 101, 20), "AOE player changed");
        check(!hint.Fresh(600, 10, 102, 20), "AOE territory changed");
        check(!hint.Fresh(600, 10, 101, 21), "AOE job changed");
        foreach (var invalid in new AreaSample[] { default, hint with { Action = 0 }, hint with { Target = 0 },
            hint with { Target = 0xE0000000 }, hint with { Minimum = 0 }, hint with { Minimum = 50 } })
            check(!invalid.Fresh(600, 10, 101, 20), "AOE invalid observation");
        check((hint with { Minimum = 1 }).Threshold == 2 && hint.Threshold == 2 &&
            (hint with { Minimum = 4 }).Threshold == 4, "AOE Wrath threshold with a two-hit floor");

        foreach (var action in new uint[] { 62, 70, 16473, 25767, 7381, 34614 })
            check(AreaShape.Read(action, 3, 2, 0, 5, 0, true, false, false) == new AreaShape(2, 5, 0),
                $"AOE circle {action}");
        check(AreaShape.Read(25860, 2, 2, 0, 8, 0, true, false, false) == new AreaShape(2, 8, 0), "Holy III");
        check(AreaShape.Read(25795, 2, 2, 25, 5, 0, false, true, false) == null, "no movement for target splash");
        check(AreaShape.Read(124, 2, 2, 0, 20, 0, true, false, false) == null, "no long-range heal");
        check(AreaShape.Read(1, 4, 2, 0, 5, 0, true, false, false) == null, "ignore weave");
        check(AreaShape.Read(1, 2, 2, 0, 5, 0, true, false, true) == null, "ignore ground-target cast");
        foreach (var (id, len, angle) in new (uint, int, int)[] { (106,12,45), (25783,12,45), (2870,12,60),
                     (25786,12,60), (7483,8,60), (7513,8,60), (24384,8,90) })
            check(AreaShape.Read(id, 3, 3, len, len, 0, false, true, false) == new AreaShape(3, len, angle), $"AOE cone {id}");
        check(AreaShape.Read(1, 3, 3, 8, 8, 0, false, true, false) == null, "unknown cone");
        check(AreaShape.Read(86, 3, 4, 10, 10, 4, false, true, false) == new AreaShape(4, 10, 2), "Doom Spike half-width");
        check(AreaShape.Read(86, 3, 4, 10, 10, 0, false, true, false) == null, "missing line width");
        check(AreaShape.Read(86, 3, 4, 10, 20, 4, false, true, false) == null, "unsupported range mismatch");
    }
}
