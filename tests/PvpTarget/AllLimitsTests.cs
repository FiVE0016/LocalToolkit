using static LocalToolkit.PvpAllLimits;

internal static class AllLimitsTests
{
    internal static void Run(Action<bool, string> check)
    {
        (uint job, uint main)[] jobs =
        [
            (20, 29485), (22, 29497), (23, 29401), (24, 29230), (25, 29662), (28, 41502),
            (30, 29515), (32, 29097), (33, 29255), (34, 29537), (35, 41498), (37, 29130),
            (38, 29432), (39, 29553), (40, 29266), (41, 39190), (42, 39215),
        ];
        var seen = new HashSet<uint>();
        foreach (var (job, main) in jobs)
        {
            var actions = Actions(job).ToArray();
            check(actions.Where(IsLimit).SequenceEqual([main]) && actions.All(seen.Add),
                $"job {job} has one gauge spender and distinct actions");
            check(Allow(main, 40, 20, 2, 2, 4, [], []) &&
                !Allow(main, 100, 0, 0, 0, float.PositiveInfinity, [], []) &&
                !Allow(main, 40, 20, 2, 2, 4, [3054], []), $"job {job} requires a fight and respects Guard");
        }
        check(Actions(19).IsEmpty && Actions(21).IsEmpty && Actions(27).IsEmpty && Actions(31).IsEmpty &&
            Actions(0).IsEmpty && Actions(99).IsEmpty, "dedicated jobs and unknown jobs have no duplicate plan");
        check(new uint[] { 29069, 29083, 29673, 29678, 29415 }.All(IsLimit) &&
            !IsLimit(29499) && !IsLimit(29469) && !IsLimit(29516) && !IsLimit(29267) &&
            !seen.Contains(29498) && !seen.Contains(29131), "free replacements and server effects never consume a second bar");
        check(!Allow(0, 50, 10, 3, 3, 3, [], []) && !Allow(29515, 50, 10, 1, 0, float.NaN, [], []) &&
            !Allow(29515, 50, 10, 1, 0, -1, [], []) && !Allow(29515, 50, 10, 1, 0, 3, [], [1302]),
            "reject unknown actions, bad distances and invulnerability");

        static bool Can(uint id, float distance, ReadOnlySpan<uint> self, ReadOnlySpan<uint> target = default,
            int enemyHp = 49) => Allow(id, 85, enemyHp, distance <= 15 ? 1 : 0, 0, distance, self, target);
        check(Can(29515, 20, [], [3054]) && !Can(29515, 20, [], [], 50) && !Can(29515, 20.1f, []) &&
            Can(29516, 20, [3192]) && !Can(29516, 20, []) && !Can(29515, 20, [3192]) &&
            !Can(29516, 5, [3192, 1345]), "NIN strictly below half HP, chain ready, bound and range gates");
        check(Can(29485, 20, [], [3054]) && !Can(29485, 20, []) && !Can(29485, 3, [1345], [3054]) &&
            Can(29537, 20, [], [3202]) && !Can(29537, 20, []) && Can(29537, 20, [], [], 20),
            "MNK Guard removal and SAM mark or finishing opportunity");
        check(Can(29497, 10, []) && !Can(29497, 11, []) && !Can(29497, 3, [3180]) &&
            Can(29499, 5, [3180]) && !Can(29499, 6, [3180]) && !Can(29499, 3, []),
            "DRG launch and close-range landing are mutually exclusive");
        check(Can(29130, 6, []) && !Can(29130, 7, []) && Can(29469, 6, [3052]) &&
            !Can(29469, 6, []) && !Finish(29469, 0, 3.5f) && Finish(29469, 0, .6f),
            "GNB preserves channel ticks before Terminal Trigger");
        check(!Can(29097, 9, []) && Allow(29097, 35, 90, 1, 0, 9, [], []) && !Can(29097, 4, [3039]) &&
            Can(41437, 10, [4290]) && Can(41434, 5, [3033]) && !Can(41434, 5, [3033, 4288]) &&
            Can(41435, 5, [3033, 4288]) && Can(41436, 5, [3033, 4289]), "DRK recovery range and dark combo states");
        check(Can(41467, 25, [4312]) && !Can(41467, 25, []) && Can(29230, 40, []) &&
            !Can(29230, 40.1f, []) && Can(41508, 25, [4332]) && !Can(41508, 25, []),
            "ranged actions may reach past the local 15y enemy count");
        check(Can(41480, 25, [4317, 3381]) && !Can(41480, 25, [4317, 3382]) &&
            Can(41481, 25, [4317, 3214]) && !Can(41481, 25, [3214]) &&
            Can(29651, 25, [3222]) && !Can(29651, 25, [3222, 3215]) && Can(29655, 25, [3222, 3215]),
            "BLM stars need the matching element and resonance uses the current stance");
        check(Can(41501, 10, [4327]) && Can(41500, 25, [4327]) && !Can(41500, 25, []) &&
            Allow(41498, 80, 0, 0, 2, float.PositiveInfinity, [], []) &&
            Allow(29266, 80, 0, 0, 2, float.PositiveInfinity, [], []) &&
            Allow(29267, 80, 0, 0, 2, float.PositiveInfinity, [3118], []) &&
            !Allow(29267, 80, 0, 0, 2, float.PositiveInfinity, [3118, 3119], []),
            "SCH transformation and RDM / SGE rescue without a hostile target");
        check(Can(39215, 8, []) && !Can(39215, 8.1f, []) && Can(39216, 25, [4118]) &&
            !Can(39216, 25, []) && Can(29432, 5, []) && !Can(29432, 16, []),
            "PCT point-blank wall and ranged follow-up, DNC charm radius");
        check(Can(29548, 8, [2863]) && Can(29543, 5, [2863]) && !Can(29543, 5, [2863, 2858]) &&
            Can(29544, 5, [2863, 2858]) && Can(29554, 25, [2863]) && Can(41458, 25, [4309]) &&
            !Finish(29554, 5, 18) && Finish(29554, 1, 12) && Finish(29554, 2, 2.8f) && !Finish(29554, 1, 0),
            "RPR alternate reaps and leave time to cast Communio before Perfectio");
        var viper = Actions(41);
        for (uint i = 0; i < 4; ++i)
        {
            check(Can(39179 + i, 5, [4090 + i]) && !Can(39179 + i, 5, []) &&
                Can(39169 + i, 5, [4094]) && !Can(39169 + i, 5, []) &&
                viper.IndexOf(39179 + i) < viper.IndexOf(39169 + i) &&
                viper.IndexOf(39169 + i) < viper.IndexOf(39173u), $"VPR legacy and generation priority {i + 1}");
        }
        check(Can(39173, 5, [4094]) && Finish(39173, 0, 10) && !Finish(39173, 0, float.NaN) &&
            Finish(39190, 0, 0), "VPR unstacked transformation can finish once other skills are unavailable");
    }
}
