using LocalToolkit;
using static LocalToolkit.PvpGuardImpact;

internal static class GuardImpactTests
{
    internal static void Run(Action<bool, string> check)
    {
        (string Job, uint Id)[] attacks =
        [
            ("PLD", 29073), ("MNK", 29478), ("WAR", 29077), ("DRG", 29499),
            ("BRD", 41964), ("WHM", 29230), ("BLM", 41480), ("SMN", 29673),
            ("SCH", 41500), ("NIN", 29506), ("MCH", 29415), ("DRK", 29097),
            ("AST", 29253), ("SAM", 29530), ("RDM", 41498), ("GNB", 29469),
            ("DNC", 41472), ("RPR", 41458), ("SGE", 41658), ("VPR", 39190),
            ("PCT", 39216),
        ];
        foreach (var (job, id) in attacks)
            check(Valuable(id), $"Guard protection includes {job} {id}");
        foreach (uint id in new uint[] { 29404, 29405, 41469, 41470, 29516, 29248, 41481,
                     29423, 29470, 29549, 41457, 39169, 39172, 43243, 43248, 43251, 43252, 43257 })
            check(Valuable(id), $"Guard protection includes burst, adjusted or role action {id}");
        foreach (uint id in new uint[] { 0, 1_000_000, 29402, 29242, 29413, 29675, 29414,
                     29069, 29401, 29255, 29662, 29678, 29266, 29267, 39215, 39185,
                     29083, 29485, 43245, 29432, 29553, 41430 })
            check(!Valuable(id), $"Do not reserve Guard cooldown for {id}");

        var instant = EstimateMs(29651, 0);
        var cast = EstimateMs(29651, 1500);
        check(instant > 0 && cast == instant + 1500, "Use actual cast duration, including instant casts");
        check(EstimateMs(29651, 1500, 2700) == 2700, "Observed total already includes casting");
        check(EstimateMs(29651, 1500, 120) == cast, "Early receipt cannot erase cast or margin");
        check(EstimateMs(29415, 0, 80) == PvpFinisherPolicy.ImpactMs, "Marksman's Spite keeps its horizon");
        check(EstimateMs(29497, 0) > EstimateMs(29499, 0), "Sky High and immediate landing differ");
        check(EstimateMs(43252, 2500) > 2500, "Comet includes its ground impact margin");
        check(EstimateMs(29412, 0) >= 3000 && EstimateMs(29409, 0) > 8000 && EstimateMs(29549, 0) > 8000,
            "Reserve enough time for turret pulses and the two delayed marks");
        check(EstimateMs(29651, -300, -100) == instant, "Reject negative timings");
        check(EstimateMs(29651, int.MaxValue, int.MaxValue) == 4000, "Cap outliers without overflow");
    }
}
