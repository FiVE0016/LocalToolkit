using LocalToolkit;

internal static class GuardHitTests
{
    internal static void Run(Action<bool, string> check)
    {
        var hits = new PvpGuardHits();
        var watch = new PvpGuardWatch();
        const uint shot = 29415, burst = 41469, drill = 29405;
        watch.Observe(1, 31, 990, true);
        watch.Observe(2, 20, 1001, false);
        watch.Used(2, 1070, 1);
        watch.Observe(2, 20, 1090, true);
        watch.Observe(3, 20, 1070, true);
        watch.Used(4, 1060, 3);
        hits.Track(1000, burst, 7, 1, false);
        hits.Track(1000, burst, 7, 1, true);
        check(!hits.Resolve(1100, shot, 7, 0, [1], watch) && !hits.Resolve(1100, burst, 8, 0, [1], watch) &&
            !hits.Resolve(1100, burst, 0, 0, [1], watch), "Match actual skill and nonzero sequence");
        check(!hits.Resolve(1100, burst, 7, 0, [], watch) && !hits.HasHits, "A confirmation alone is not damage");
        check(hits.Resolve(1100, burst, 7, 0, [0, 0xE0000000, 1, 1, 2, 3, 4], watch), "Positive target effects");
        var row = hits.Rows[(burst, false)];
        check(row.Hits == 4 && row.Before == 1 && row.After == 1 && row.Uncertain == 1 &&
            row.Splash == 2 && row.Overlaps == 3 && hits.Rows.Count == 1, "Primary, splash and Guard bridge separated");
        check(!hits.Resolve(1130, burst, 7, 0, [1, 2], watch) && hits.ObservedMs(burst) == 100,
            "Duplicate effects do not inflate hits or delay");
        hits.Track(1100, shot, 8, 1, false);
        check(!hits.Resolve(1150, shot, 8, 579, [1], watch) && !hits.Resolve(1160, shot, 8, 0, [1], watch),
            "Rejected requests do not count");
        hits.Track(1100, burst, 10, 1, true);
        check(hits.Resolve(1200, burst, 10, 0, [1], watch) && hits.Rows[(burst, true)].Before == 1 &&
            hits.Rows[(burst, false)].Hits == 4, "External actions stay separate");
        hits.Track(1100, drill, 11, 1, true);
        check(hits.Resolve(1200, drill, 11, 0, [1], watch) && hits.Describe(id => id.ToString()).Contains("穿防"),
            "Overlap on piercing skills does not imply a wasted attack");
        hits.Track(1100, shot, 12, 1, false);
        check(!hits.Resolve(7200, shot, 12, 0, [1], watch), "Stale requests excluded");
        hits.Track(1100, 29402, 13, 1, false);
        check(!hits.Resolve(1300, 29402, 13, 0, [1], watch), "Basic attacks stay out of burst report");
        check(hits.Describe(id => id.ToString()).Contains("手动/其他") &&
            new PvpGuardHits().Describe(id => id.ToString()).Length == 0, "Report has no false empty rows");
    }
}
