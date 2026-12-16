using LocalToolkit;
using static LocalToolkit.PvpExecution;
using static LocalToolkit.PvpTargetPolicy;

internal static class ExecutionTests
{
    internal static void Run(Action<bool, string> check)
    {
        uint[] jobs = [19, 21, 32, 37, 24, 28, 33, 40, 20, 22, 30, 34, 39, 41, 23, 31, 38, 25, 27, 35, 42];
        foreach (var job in jobs)
        {
            var id = BasicAttack(job);
            var hit = Estimate(id, [], 431);
            check(hit > 0 && Lethal(id, hit, [], 431) && !Lethal(id, hit + 1, [], 431),
                $"Seal Rock execution threshold for job {job}");
        }
        check(!Lethal(SingleTarget, 1) && !Lethal(9, 1) && !Lethal(29409, 1) &&
            !Lethal(29233, 1) && !Lethal(29091, 1) && !Lethal(29404, 1), "excluded execution buttons");
        check(!Lethal(29074, 0) && !Lethal(29074, double.NaN) && !Lethal(29074, double.PositiveInfinity),
            "no dead or invalid execution targets");
        check(!Lethal(29074, 3000, [], 431) && Lethal(29076, 3000, [], 431), "resolved combo hit");
        check(!Lethal(29405, 8000, [], 431) && Lethal(29405, 8000, [3158], 431),
            "Analysis only while present");
        check(Estimate(29406, [3158], 431) == 2700, "no future Bioblaster ticks");
        check(Estimate(29402, [4333, 4480], 431) < Estimate(29402, [4333], 431) &&
            Estimate(29402, [4333], 431) < Estimate(29402, [], 431), "outgoing debuffs");
        check(Estimate(29077, [], 431) < Estimate(29077, [], 1032), "large battle reserve");

        static bool Finish(uint id, int shield, params uint[] statuses) => Lethal(id,
            EffectiveHp(4000, 60000, shield, PvpMitigation.DamageTaken(id, statuses, [])), [], 431);
        check(Finish(29077, 0) && !Finish(29077, 5) && !Finish(29077, 0, 1978), "HP barrier and mitigation");
        check(!Finish(29077, 0, 3054) && Finish(43251, 0, 3054) && !Finish(43251, 0, 3054, 1978),
            "Eagle Eye bypasses only Guard");
        foreach (uint status in new uint[] { 1301, 1302, 3039, 3119 })
            check(!Finish(43251, 0, status), $"protected execution target {status}");
    }
}
