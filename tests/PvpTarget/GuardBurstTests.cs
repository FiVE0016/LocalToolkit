using LocalToolkit;
using static LocalToolkit.PvpGuardImpact;

internal static class GuardBurstTests
{
    internal static void Run(Action<bool, string> check)
    {
        Classification(check);
        Spending(check);
    }

    private static void Classification(Action<bool, string> check)
    {
        // Scholar's offensive Seraph spell replaces Broil. Seraphism itself
        // cleanses or shields the party, so neither button waits on Guard.
        (uint Job, uint Example, bool Wait)[] jobs =
        [
            (19, 29073, true), (20, 41448, true), (21, 29077, true), (22, 29497, true),
            (23, 41467, true), (24, 29230, true), (25, 29662, true), (27, 29673, true),
            (28, 41500, false), (30, 29515, false), (31, 29415, true), (32, 29097, true),
            (33, 29253, true), (34, 29537, false), (35, 41498, true), (37, 29130, true),
            (38, 41472, true), (39, 41458, true), (40, 29260, true), (41, 39190, true),
            (42, 39216, true),
        ];
        foreach (var (job, example, wait) in jobs)
        {
            var basic = PvpTargetPolicy.BasicAttack(job);
            check(basic != 0 && !Reserve(basic), $"Job {job} can use its basic PvP attack");
            check(Reserve(example) == wait, $"Job {job} Guard reservation for {example}");
        }
        foreach (uint id in new uint[] { 29061, 41428, 41429, 41444, 41445, 41446, 29478, 29078,
                     41449, 29489, 41450, 29392, 41499, 30896, 29650, 29651, 29655, 41473, 41474,
                     29665, 41482, 41500, 41468, 41434, 41435, 41436, 29527, 29528, 41491, 29101,
                     29419, 29543, 29544, 41456, 39169, 39170, 39171, 39172, 39195, 39196 })
            check(Valuable(id) && !Reserve(id), $"Transformed combo {id} is tracked without stalling");
        foreach (uint id in new uint[] { 29083, 29432, 29553, 29054, 29069,
                     29255, 29266, 29267, 29401, 29678, 39215, 41502, 0, 1_000_000 })
            check(!Reserve(id), $"Guard breakers, utility and unresolved buttons remain unrestricted: {id}");
        check(!Valuable(29662) && Reserve(29662), "Offensive Soul Resonance spends LB before its first hit");
        foreach (uint id in new uint[] { 29404, 29409, 29412, 41469, 41470, 43243, 43252, 43257 })
            check(Reserve(id), $"Reserve independent burst or ground action {id}");
    }

    private static void Spending(Action<bool, string> check)
    {
        const uint enemy = 42, job = 31, shot = 29415;
        var watch = new PvpGuardWatch();
        bool Spend(long now, uint action = shot, ReadOnlySpan<uint> target = default,
            ReadOnlySpan<uint> own = default) =>
            watch.CanSpend(enemy, now, EstimateMs(action, 0), action, target, own);

        check(!Spend(9900), "Unknown enemy is not a confirmed opening");
        foreach (var breaker in new uint[] { 29485, 43245 })
            check(Reserve(breaker) && !Spend(9900, breaker) && Spend(9900, breaker, [3054]) &&
                !Spend(9900, breaker, [3054, 1302]), "Damaging breakers require actual Guard or an opening");
        watch.Observe(enemy, job, 9950, false);
        check(!Spend(9950), "An empty status list alone does not prove Guard is on cooldown");
        watch.Used(enemy, 10000, 1);
        check(!Spend(10010), "Pending Guard vetoes spending before the status appears");
        watch.Observe(enemy, job, 10100, true);
        watch.Observe(enemy, job, 10950, true);
        check(!Spend(11000), "A missing live effect cannot override the active Guard observation");
        watch.Observe(enemy, job, 12000, false);
        check(Spend(12000) && !watch.CanSpend(enemy + 1, 12000, 1500, shot, [], []),
            "Confirmed end permits only the enemy actually observed");
        check(!Spend(12000, shot, [3180]), "Sky High is not a valid burst target");
        check(!watch.CanSpend(enemy, 12000, 0, shot, [], []) &&
            !watch.CanSpend(enemy, 12000, -1, shot, [], []), "Invalid impact estimates cannot authorize a burst");
        check(!Spend(12000, target: [3054]) && !Spend(12000, target: [3673]),
            "Live Guard or weakened Guard supersedes a previously observed opening");
        foreach (uint effect in new uint[] { 1301, 1302, 3039 })
            check(!Spend(12000, target: [effect]) && !Spend(12000, 29405, [effect]),
                $"Invulnerability, redirection or HP floor still applies after Guard: {effect}");
        check(!Spend(12000, target: [3119]) && !Spend(12000, target: [3119, 3120]) &&
            Spend(12000, shot, [3119], [3120]) && Spend(12000, target: [3118]),
            "Sage field checks Pain on the attacker and protection on the recipient");
        check(Spend(12000, target: [1978]), "Ordinary damage reduction is not immunity");
        foreach (uint id in new uint[] { 29405, 43251, 43248, 29490, 29503, 29515, 29516, 29537,
                     41488, 41489, 41490, 39174, 39175, 39176, 39177, 39178, 39179, 39180, 39181, 39182 })
        {
            check(PvpMitigation.PiercesGuard(id) && PvpMitigation.BypassesGuard(id) && !Reserve(id) &&
                CheckTarget(id) && watch.CanSpend(enemy + 1, 12000, 0, id, [], []) && Spend(12000, id),
                $"Piercing action {id} needs no prior Guard, timing estimate or recent sighting");
            foreach (var effect in new uint[] { 1301, 1302, 3039, 3119, 3180 })
                check(!watch.CanSpend(enemy + 1, 12000, 0, id, [effect], []),
                    $"Piercing action {id} still checks protection {effect}");
            foreach (var guard in new uint[] { 3054, 3673 })
                check(Spend(12000, id, [guard]) && PvpGuardPolicy.Skip(true, id, 60000, 60000, 0, [guard], [], 431) &&
                    !PvpGuardPolicy.Skip(true, id, 1, 60000, 0, [guard], [], 431) &&
                    !PvpGuardPolicy.Skip(false, id, 60000, 60000, 0, [guard], [], 431),
                    $"Active Guard filter remains independent of burst timing for {id} on {guard}");
        }
        check(Valuable(29405) && Valuable(43251) && !PvpMitigation.PiercesGuard(41476) &&
            !PvpMitigation.PiercesGuard(41477) && PvpMitigation.BypassesGuard(41477),
            "Piercing attacks remain reportable and Wreath of Fire only affects its own damage effect");
        check(!Spend(12451), "A stale sighting cannot authorize spending");
        watch.Observe(enemy, job, 37999, false);
        check(Spend(37999) && !Spend(38000) && Spend(38000, 41469),
            "A faster shot can still land when the LB reaches the recast safety margin");
        watch.Observe(enemy, job, 39500, false);
        check(!Spend(39500) && Spend(39500, 29405) && Spend(39500, 43251),
            "Only attacks affected by Guard care about the expired cooldown");
        watch.Used(enemy, 40000, 2);
        watch.Observe(enemy, job, 40050, true);
        check(!Spend(40050) && Spend(40050, 29405) && Spend(40050, 43251),
            "A fresh Guard cancels the opening without applying the timing rule to piercing actions");
        watch.Observe(enemy, job, 41000, false);
        check(Spend(41000), "The next observed end grants a new opening");
    }
}
