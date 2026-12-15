using static LocalToolkit.PvpAbilityPolicy;
using static LocalToolkit.PvpTargetPolicy;

internal static class AbilityTests
{
    internal static void Run(Action<bool, string> check)
    {
        Survival(check);
        JobActions(check);
        RoleActions(check);
        FacingAndFallback(check);
    }

    private static void Survival(Action<bool, string> check)
    {
        check(Purify == 29056 && Guard == 29054 && Recuperate == 29711 && RoleSlot == 43259, "CN PvP buttons");
        check(!Low(0, 100, 100) && !Low(1, 0, 100), "no threshold for dead or missing HP");
        check(!Low(100, 100, 100) && !Low(101, 100, 100), "no threshold at or above full HP");
        check(!Low(1, 100, -1) && Low(99, 100, 101), "bound percentage to 0..100");
        check(Low(1, 3, 34) && !Low(1, 3, 33), "fractional HP is not rounded down");
        check(Low(2_147_483_647, uint.MaxValue, 50) && !Low(2_147_483_648, uint.MaxValue, 50),
            "threshold comparison avoids 32-bit overflow");
        check(CanHeal(39000, 60000, 2000, 65), "Recuperate at exact HP and MP thresholds");
        check(!CanHeal(39001, 60000, 2000, 65), "Recuperate one HP above threshold");
        check(!CanHeal(1, 60000, 1999, 65), "Recuperate one MP short");
        check(CanHeal(10, 100, 2000, -1) && !CanHeal(11, 100, 2000, -1), "minimum heal threshold 10");
        check(CanHeal(90, 100, 2000, 101) && !CanHeal(91, 100, 2000, 101), "maximum heal threshold 90");
        check(CanGuard(25, 100, 25, []) && !CanGuard(26, 100, 25, []), "Guard inclusive threshold");
        check(CanGuard(5, 100, 0, []) && !CanGuard(6, 100, 0, []), "minimum Guard threshold 5");
        check(CanGuard(50, 100, 100, []) && !CanGuard(51, 100, 100, []), "maximum Guard threshold 50");
        foreach (var status in new uint[] { 3021, 3054, 3673 })
            check(!CanGuard(1, 100, 25, [status]), $"Guard disabled or already active {status}");
        foreach (var control in new uint[] { 1343, 1347, 3219, 3085 })
        {
            check(NeedsPurify(2000, [control]), $"Purify disabling effect {control} at cost");
            check(!NeedsPurify(1999, [control]), $"insufficient MP for Purify {control}");
            check(!NeedsPurify(2000, [control, 3248]), $"Resilience prevents redundant Purify {control}");
        }
        check(!NeedsPurify(10000, []), "no cleanse without a control effect");
        check(!NeedsPurify(10000, [1344, 1345]), "do not spend MP on movement restrictions alone");
        check(!NeedsPurify(10000, [1346, 1348, 3022, 3023, 3024]), "ignore unlisted and unpurifiable effects");
        check(NeedsPurify(2000, [1345, 1343]), "a movement restriction cannot hide a stun");
    }

    private static void JobActions(Action<bool, string> check)
    {
        var shields = new (uint Job, uint Skill)[]
        {
            (19, 29067), (24, 29227), (27, 29670), (32, 29093),
            (35, 41496), (37, 41443), (39, 29552), (42, 39211),
        };
        foreach (var (job, skill) in shields)
        {
            check(JobDefense(job, 75, 100, 0, [], 0) == skill, $"job {job} at defensive threshold");
            check(JobDefense(job, 76, 100, 0, [], 0) == 0, $"job {job} above defensive threshold");
            check(JobDefense(job, 10, 100, 1, [], 0) == 0, $"job {job} has a shield");
        }
        foreach (var job in new uint[] { 0, 21, 22, 23, 25, 28, 30, 31, 33, 40, 41, uint.MaxValue })
            check(JobDefense(job, 1, 100, 0, [], 0) == 0, $"no self-defense substitution for job {job}");
        check(JobDefense(38, 30000, 40000, 5, [], 0) == 29429, "Curing Waltz at 10000 missing HP");
        check(JobDefense(38, 29997, 39996, 0, [], 0) == 0, "Curing Waltz below 10000 missing HP");
        check(JobDefense(38, 45001, 60000, 0, [], 0) == 0, "Curing Waltz still needs low HP");
        check(JobDefense(34, 75, 100, 50, [], 0) == 29533, "Chiten can coexist with a shield");
        check(JobDefense(34, 50, 100, 0, [1240], 0) == 0, "do not repeat active Chiten");
        check(JobDefense(20, 85, 100, 1, [], 0) == 29482, "Riddle of Earth at 85 percent");
        check(JobDefense(20, 86, 100, 0, [], 0) == 0, "Riddle of Earth above threshold");
        check(JobDefense(20, 60, 100, 0, [3171], 8) == 29483, "Earth's Reply at 60 percent");
        check(JobDefense(20, 61, 100, 0, [3171], 2.01f) == 0, "let Earth accumulate above 60 percent");
        check(JobDefense(20, 95, 100, 0, [3171], 2) == 29483, "Earth's Reply within two seconds of expiry");
        check(JobDefense(20, 95, 100, 0, [3171], 0) == 0, "zero remaining time cannot force Earth's Reply");
        check(JobDefense(20, 95, 100, 0, [], 1) == 0, "time alone cannot enable Earth's Reply");

        foreach (var (tool, ready) in new (uint, uint)[] { (29405, 3150), (29407, 3152) })
        {
            check(BoostTool(tool, [ready]), $"Analysis before primed tool {tool}");
            check(!BoostTool(tool, []), $"unprimed tool {tool}");
            foreach (var exclusion in new uint[] { 3158, 3149, 2018 })
                check(!BoostTool(tool, [ready, exclusion]), $"Analysis for {tool} disabled by {exclusion}");
        }
        check(!BoostTool(29405, [3152]) && !BoostTool(29407, [3150]), "tool and priming status must match");
        foreach (var other in new uint[] { 29402, 29406, 29408, 29414, 41468 })
            check(!BoostTool(other, [3150, 3152]), $"no Analysis for action {other}");
        check(Weave(.75f) && Weave(2.5f), "sufficient cooldown window");
        foreach (var remaining in new[] { .749f, 0, -1, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            check(!Weave(remaining), $"reject unavailable weave window {remaining}");
    }

    private static void RoleActions(Action<bool, string> check)
    {
        check(RoleAttack(43248, 25, 100, 18000), "Smite at 25 percent");
        check(!RoleAttack(43248, 25, 100, 18001), "Smite cannot finish through a large barrier");
        check(RoleAttack(43248, 26, 100, 6000), "Smite at base damage");
        check(!RoleAttack(43248, 26, 100, 6001), "Smite above both thresholds");
        check(RoleAttack(43251, 10, 100, 12000) && !RoleAttack(43251, 10, 100, 12001),
            "Eagle Eye Shot uses effective HP");
        foreach (var action in new uint[] { 43254, 43257, 43291 })
            check(RoleAttack(action, 100, 100, 60000), $"eligible offensive role skill {action}");
        foreach (var effective in new[] { 0, -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            check(!RoleAttack(43248, 1, 100, effective), $"invalid effective HP {effective} overrides execute");
        check(!RoleAttack(43254, 0, 100, 1) && !RoleAttack(43254, 1, 0, 1), "reject missing or dead target");
        check(RoleSelf(43244, 60, 100) && !RoleSelf(43244, 61, 100), "Rampart at 60 percent");
        check(RoleSelf(43246, 80, 100) && !RoleSelf(43246, 81, 100), "Bloodbath at 80 percent");
        check(RoleSelf(43249, 100, 100) && RoleSelf(43250, 100, 100), "ranged offensive buffs at full HP");
        foreach (var action in new uint[] { 0, 43245, 43247, RoleSlot, SingleTarget })
            check(!RoleSelf(action, 1, 100) && !RoleAttack(action, 1, 100, 1), $"no auto role use for {action}");
        check(!RoleSelf(43251, 1, 100) && !RoleAttack(43244, 1, 100, 1), "separate self and hostile role skills");
    }

    private static void FacingAndFallback(Action<bool, string> check)
    {
        check(MayFace(565, true, 5, 5, -1), "565, behind and just within reach");
        check(MayFace(565, true, 0, 5, .984f), "565, overlapping hitboxes, outside facing tolerance");
        check(!MayFace(565, true, 5.01f, 5, -1), "turning cannot fix insufficient range");
        check(!MayFace(565, false, 3, 5, -1), "no turn for nondirectional skill");
        check(!MayFace(565, true, -1, 5, 0) && !MayFace(565, true, float.NaN, 5, 0), "invalid target distance");
        foreach (var dot in new[] { .985f, 1f, -1.01f, float.NaN })
            check(!MayFace(565, true, 3, 5, dot), $"do not turn again at dot {dot}");
        foreach (var code in new uint[] { 0, 563, 564, 566, 580, 581 })
            check(!MayFace(code, true, 3, 5, -1), $"no facing retry for result {code}");
        check(MaySubstitute(29406, 29402, 565), "out-of-reach Bioblaster may fall back to Blast Charge");
        check(!MaySubstitute(29402, 29402, 565), "no retry loop on the same skill");
        foreach (var code in new uint[] { 580, 581 })
            check(!MaySubstitute(29406, 29402, code), $"preserve blocking status {code}");
        foreach (var invalid in new uint[] { 0, SingleTarget, 1_000_004, uint.MaxValue })
        {
            check(!MaySubstitute(invalid, 29402, 565), $"no fallback for missing or disabled recommendation {invalid}");
            check(!MaySubstitute(29406, invalid, 565), $"no fallback to invalid skill {invalid}");
        }
    }
}
