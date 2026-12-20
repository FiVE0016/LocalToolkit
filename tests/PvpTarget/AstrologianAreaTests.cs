using System.Numerics;
using LocalToolkit;
using Area = LocalToolkit.PvpAstrologianArea;
using Rank = LocalToolkit.PvpTargetPolicy.Rank;

internal static class AstrologianAreaTests
{
    internal static void Run(Action<bool, string> check)
    {
        var center = new Vector3(12, 3, -4);
        foreach (var (action, radius) in new[] { (29244u, 8), (29248u, 8), (41508u, 5) })
        {
            check(Area.Radius(action) == radius && Area.Eligible(action, [], []) &&
                Area.Eligible(action, [4096], []), $"AST {action} counts vulnerable and partially mitigated enemies");
            check(!Area.Eligible(action, [3054], []) && !Area.Eligible(action, [3673], []) &&
                !Area.Eligible(action, [1301], []) && !Area.Eligible(action, [1302], []) &&
                !Area.Eligible(action, [3039], []), $"AST {action} excludes both Guards and invulnerability");
            check(!Area.Eligible(action, [3119], []) && Area.Eligible(action, [3119], [3120]),
                $"AST {action} checks Sage field immunity against the caster");
            Vector3[] contacts =
            [
                center, center + radius * Vector3.UnitX, center - radius * Vector3.UnitZ,
                center + (radius + .01f) * Vector3.UnitY, center + (radius + .01f) * Vector3.UnitX,
                center + new Vector3(radius, 0, 1), new Vector3(float.NaN),
            ];
            check(Area.Coverage(action, center, contacts) == 3 && Area.Coverage(action, center, []) == 0,
                $"AST {action} uses the inclusive {radius}y sphere around the selected enemy");
        }
        foreach (var action in new uint[] { 0, 29242, 29245, 29253, 29255 })
            check(Area.Radius(action) == 0 && !Area.Eligible(action, [], []) &&
                Area.Coverage(action, center, [center]) == 0, $"AST {action} has no enemy cluster preference");

        var isolated = center + 17 * Vector3.UnitZ;
        Vector3[] enemies = [center, center + 6 * Vector3.UnitX, center - 6 * Vector3.UnitX, isolated];
        var group = new Rank(45000, false, 21, 1, Coverage: Area.Coverage(29244, center, enemies));
        var solo = new Rank(30000, true, 10, 2, Coverage: Area.Coverage(29244, isolated, enemies));
        check(group.BetterThan(solo, false) && !group.BetterThan(solo, true),
            "AST Gravity prefers the cluster while respecting manual selection");
        check(!group.BetterThan(solo with { Lethal = true }, false) &&
            !group.BetterThan(solo with { Focus = 1 }, false),
            "AST coverage cannot override execution or party focus");
        var oracle = group with { Coverage = Area.Coverage(41508, center, enemies) };
        check(oracle.Coverage == solo.Coverage && solo.BetterThan(oracle, false),
            "AST Oracle ignores the 6y neighbors and falls back to lower HP at equal coverage");

        static bool Limit(int enemies, int hurt, float distance, ReadOnlySpan<uint> self = default) =>
            PvpAllLimits.Allow(29255, 100, 100, enemies, hurt, distance, self, []);
        check(Limit(2, 0, 15) && Limit(1, 1, 15) && !Limit(2, 1, 15.01f),
            "AST limit supports a fight with multiple enemies or a hurt ally within 15y");
        check(!Limit(2, 1, 4, [3105]) && !Limit(2, 1, 4, [4332]),
            "AST limit does not overlap an existing effect");
        check(!Limit(1, 0, 1) && !Limit(1, 0, 5), "AST limit is saved in a full-health melee duel");
    }
}
