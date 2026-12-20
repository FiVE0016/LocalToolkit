using LocalToolkit;
using static LocalToolkit.PvpRadarRange;

internal static class RotationRangeTests
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var job in Jobs)
        {
            var basic = Default(job, 0);
            foreach (var delta in new[] { -24, -8, -2, 0, 1, 4, 7, 95 })
            {
                var offset = ActionOffset(job, basic, delta);
                check(offset == delta && Search(0, offset) == 0 && Search(-1, offset) == -1,
                    $"job {job} applies signed change {delta} to targeted actions only");
                foreach (var reach in new[] { 5, 8, 10, 12, 15, 20, 25, 30, 40, 50 })
                    check(Search(reach, offset) == Math.Max(1, reach + delta), $"job {job} {reach}m adjustment {delta}");
            }
            check(ActionOffset(job, basic, -2, basic + 6) == 6 &&
                ActionOffset(job, basic, 6, basic - 2) == -2 && ActionOffset(job, basic, -5, basic) == 0,
                $"job {job} independent range follows its own saved difference");
        }
        check(ActionOffset(0, 0, 3) == 0 && ActionOffset(36, 25, -2) == 0, "unsupported jobs excluded");
        foreach (var shift in new[] { -4, 0, 2, 6 })
        {
            bool Limit(float d) => PvpAllLimits.Allow(29230, 100, 40, 1, 0, d, [], [], offset: shift);
            bool Aid(float d) => PvpHealerSupport.Allow(29093, 90, 40, false, 0, 1, d, [], [], offset: shift);
            check(Limit(40 + shift) && !Limit(40.1f + shift), $"WHM LB follows {shift}");
            check(Aid(30 + shift) && !Aid(30.1f + shift), $"DRK ally barrier follows {shift}");
            check(PvpWarriorPolicy.CanPull(15 + shift, [], [], shift) &&
                !PvpWarriorPolicy.CanPull(15.1f + shift, [], [], shift) &&
                !PvpWarriorPolicy.CanPull(15 + shift, [3054], [], shift), $"WAR pull and guard {shift}");
            check(PvpWarriorPolicy.UseScream(12 + shift, true, 1, 90, 100, shift) &&
                !PvpWarriorPolicy.UseScream(12.1f + shift, true, 1, 90, 100, shift), $"WAR LB follows {shift}");
        }
        check(!PvpHealerSupport.Allow(29066, 90, 40, false, 1, 1, 11, [], [], offset: 8) &&
            !PvpAllLimits.Allow(29097, 40, 40, 4, 0, 11, [], [], offset: 8),
            "custom search cannot enlarge tether distance or a self attack's actual effect");
    }
}
