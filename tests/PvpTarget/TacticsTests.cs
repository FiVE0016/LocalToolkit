using LocalToolkit;
using static LocalToolkit.PvpTargetPolicy;
using static LocalToolkit.PvpAbilityPolicy;

internal static class TacticsTests
{
    internal static void Run(Action<bool, string> check)
    {
        PartyHits(check);
        Selection(check);
        Burst(check);
        GuardFallback(check);
        var viable = new Rank(42000, false, 17, 2);
        var distant = new Rank(10000, false, 24.9f, 50, Leaving: true);
        check(PvpMachinistPolicy.LeavingRange(24.8f, 22, 500) &&
            !PvpMachinistPolicy.LeavingRange(24.8f, 25, 500) &&
            !PvpMachinistPolicy.LeavingRange(24.8f, 22, 2000) &&
            !PvpMachinistPolicy.LeavingRange(23.8f, 22, 500), "near-limit cast risk requires a recent outward trend");
        check(distant.BetterThan(default, true) && viable.BetterThan(distant, true) &&
            (distant with { Current = true }).BetterThan(viable, true) &&
            (distant with { Focus = 1 }).BetterThan(viable, true), "do not lose the only, preferred or focused target");
        var blocked = new Rank(5000, true, 12, 3);
        check(viable.BetterTurnThan(default, true, 565, true, 25, -1) &&
            !blocked.BetterTurnThan(viable, true, 562, true, 25, -1) &&
            !blocked.BetterTurnThan(viable, true, 566, true, 25, -1), "obstruction never replaces a viable turn");
        check(blocked.BetterTurnThan(viable, true, 565, true, 25, -1) &&
            !viable.BetterTurnThan(blocked, true, 565, true, 25, -1), "keep normal priority between valid turns");
        check(DeferManualPause(SingleTarget, true, 0, 0xE0000000) && DeferManualPause(SingleTarget, true, 0, 0) &&
            !DeferManualPause(SingleTarget, true, 3, 0) && !DeferManualPause(SingleTarget, true, 0, 3) &&
            !DeferManualPause(SingleTarget, false, 0, 0) && !DeferManualPause(29402, true, 0, 0),
            "only an empty virtual single-target key with routing enabled defers the pause");
    }

    private static void PartyHits(Action<bool, string> check)
    {
        var focus = new PvpFocusTracker();
        check(!focus.Record(0, 2, 10) && focus.Count(0, 10) == 0, "no votes before party is known");
        focus.SetParty(1, [1, 2, 3, 3, 0, 0xE0000000]);
        check(focus.IsTeammate(2) && focus.IsTeammate(3), "party entries registered");
        foreach (var source in new uint[] { 0, 1, 4, 0xE0000000 })
            check(!focus.IsTeammate(source) && !focus.Record(100, source, 10), $"exclude vote source {source}");
        check(focus.Count(100, 10) == 0 && focus.Count(100, 0) == 0, "empty party slots do not vote");
        check(focus.Record(100, 2, 10) && focus.Record(200, 2, 10) && focus.Count(200, 10) == 1,
            "repeated hits refresh a single teammate vote");
        check(focus.Record(250, 3, 10) && focus.Count(250, 10) == 2, "distinct teammates add votes");
        foreach (var target in new uint[] { 0, 0xE0000000, 1, 2, 3 })
            check(!focus.Record(300, 2, target) && focus.Count(300, 10) == 2 && focus.Count(300, target) == 0,
                $"invalid target {target} leaves votes unchanged");
        check(focus.Record(400, 2, 11) && focus.Count(400, 10) == 1 && focus.Count(400, 11) == 1,
            "changing targets moves only the attacker's vote");
        check(!focus.Record(399, 2, 10) && focus.Count(401, 11) == 1, "ignore out-of-order target changes");
        check(focus.Count(399, 11) == 0, "future votes cannot affect earlier actions");
        focus.SetParty(1, [3, 2, 1]);
        check(focus.Count(500, 10) == 1 && focus.Count(500, 11) == 1, "party reorder preserves votes");
        focus.SetParty(1, [1, 2, 4]);
        check(!focus.IsTeammate(3) && !focus.Record(600, 3, 10) && focus.Count(600, 10) == 0,
            "departing teammate loses vote immediately");
        check(focus.IsTeammate(4) && focus.Count(600, 11) == 1, "new teammate inherits no vote");
        check(focus.Count(2400, 11) == 1 && focus.Count(2401, 11) == 0, "two-second window includes exact endpoint");
        focus.Record(3000, 2, 11);
        focus.Record(3000, 4, 12);
        focus.SetParty(2, [1, 2, 4]);
        check(!focus.IsTeammate(2) && focus.Count(3000, 11) == 0, "new local player no longer votes");
        check(focus.IsTeammate(4) && focus.Count(3000, 12) == 0, "switching players clears even shared teammates' votes");
        focus.SetParty(2, []);
        check(!focus.IsTeammate(4), "empty party drops all members");
        foreach (var missing in new uint[] { 0, 0xE0000000 })
        {
            focus.SetParty(1, [1, 2]);
            focus.Record(3100, 2, 10);
            focus.SetParty(missing, [1, 2]);
            check(!focus.IsTeammate(2) && focus.Count(3100, 10) == 0, $"missing local player {missing}");
        }
        focus.SetParty(1, [1, 2]);
        focus.Record(3200, 2, 10);
        focus.Reset();
        check(!focus.IsTeammate(2) && focus.Count(3200, 10) == 0, "no party state across matches");
    }

    private static void Selection(Action<bool, string> check)
    {
        var focus = new PvpFocusTracker();
        focus.SetParty(1, [1, 2, 3, 4]);
        var low = new Rank(1000, true, 2, 10);
        var high = new Rank(30000, false, 20, 11);
        Rank At(Rank enemy, long ms) => enemy with { Focus = focus.Count(ms, (uint)enemy.Id) };
        check(low.BetterThan(high, false), "no focus falls back to effective HP");
        focus.Record(100, 2, 11);
        focus.Record(150, 3, 11);
        focus.Record(200, 4, 10);
        var a = At(low, 200);
        var b = At(high, 200);
        check(b.BetterThan(a, false) && !a.BetterThan(b, false), "more teammates beat HP and distance");
        check(a.BetterThan(b, true) && !b.BetterThan(a, true), "valid manual preference outranks focus");
        check(b.BetterThan(a with { Current = false }, true), "no manual selection leaves focus active");
        var equal = a with { Focus = b.Focus };
        check(equal.BetterThan(b, false), "effective HP decides equal focus");
        check((equal with { Hp = b.Hp, Distance = 25 }).BetterThan(b, false), "equal focus and HP preserve selection");
        check((b with { Distance = 19 }).BetterThan(b, false), "distance decides remaining tie");
        check((b with { Id = 9 }).BetterThan(b, false), "stable final tie by ID");
        var immune = b with
        {
            Current = true,
            Hp = EffectiveHp(1, 50000, 0, PvpMitigation.DamageTaken(29405, [1302], [])),
        };
        check(!immune.BetterThan(default, true) && !immune.BetterThan(a, true),
            "manual focus cannot make an invulnerable enemy eligible");
        check(!(b with { Distance = float.NaN }).BetterThan(a, false), "invalid position defeats focus");
        Rank Guarded(uint attack, params uint[] statuses) => b with
        {
            Focus = PvpMitigation.CanFocus(attack, statuses) ? b.Focus : 0,
            Hp = EffectiveHp(30000, 50000, 0, PvpMitigation.DamageTaken(attack, statuses, [])),
        };
        check(!Guarded(29402, 3054).BetterThan(a, false), "normal Guard suppresses focus on Blast Charge");
        check(Guarded(29405, 3054).BetterThan(a, false), "Drill retains focus through Guard");
        check(Guarded(43251, 3054).BetterThan(a, false), "Eagle Eye Shot retains focus through Guard");
        check(Guarded(29402, 3673).BetterThan(a, false), "weakened Guard accepts focus");
        check(Guarded(29402, 3054, 3673).BetterThan(a, false), "weakened Guard supersedes normal Guard");
        check(!Guarded(29405, 3054, 1302).BetterThan(a, false), "Guard bypass still cannot attack immunity");
        focus.Record(201, 2, 10);
        check(At(low, 201).BetterThan(At(high, 201), false), "target switch flips the majority");
        check(At(low, 2202).Focus == 0 && At(high, 2202).Focus == 0 &&
            At(low, 2202).BetterThan(At(high, 2202), false), "expired votes restore normal ranking");
    }

    private static void Burst(Action<bool, string> check)
    {
        var burst = new PvpBurstTracker();
        check(!burst.Sample(0, 7500, 10000) && burst.DropPercent == 0, "first sample sets a baseline");
        check(burst.Sample(1000, 5500, 10000) && burst.Threatened && burst.DropPercent == 20,
            "20 percent drop to 55 percent at exactly one second");
        check(!burst.Sample(1001, 5500, 10000) && !burst.Threatened && burst.DropPercent == 0,
            "expired peak removed even with a recent intermediate sample");
        burst.Reset();
        burst.Sample(2000, 7499, 10000);
        check(!burst.Sample(2200, 5500, 10000) && burst.DropPercent == 19, "one HP short of burst threshold");
        burst.Sample(2300, 9000, 10000);
        check(!burst.Sample(2400, 5501, 10000) && burst.DropPercent == 34, "one HP above danger threshold");
        check(burst.Sample(2500, 5500, 10000) && burst.DropPercent == 35, "a heal can establish the new peak");

        burst.Reset();
        burst.Sample(3000, 72, 100);
        check(burst.Sample(3100, 48, 100) && burst.DropPercent == 24, "sharp hit detected");
        check(!burst.Sample(3200, 55, 100) && burst.DropPercent == 17, "healing reduces net loss immediately");
        check(!burst.Sample(3300, 53, 100) && burst.DropPercent == 19, "do not sum damage across healing");
        check(!burst.Sample(3400, 45, 150) && burst.DropPercent == 0, "maximum HP increase resets peak");
        check(!burst.Sample(3500, 10, 100) && burst.DropPercent == 0, "maximum HP decrease resets peak");
        burst.Sample(3600, 100, 100);
        check(burst.Sample(3700, 40, 100), "damage after maximum change is tracked");
        check(!burst.Sample(3800, 0, 100) && !burst.Threatened && burst.DropPercent == 0, "death clears danger");
        check(!burst.Sample(3900, 10, 100) && burst.DropPercent == 0, "revive starts a new baseline");
        check(!burst.Sample(4000, 101, 100) && !burst.Sample(4100, 0, 0), "ignore invalid health");
        burst.Sample(4200, 100, 100);
        check(!burst.Sample(5201, 1, 100) && burst.DropPercent == 0, "sampling gap beyond one second");
        burst.Sample(5400, 100, 100);
        check(!burst.Sample(5300, 20, 100) && burst.DropPercent == 0, "time rollback discards the previous peak");
        burst.Sample(6000, uint.MaxValue, uint.MaxValue);
        check(burst.Sample(6001, uint.MaxValue / 2, uint.MaxValue) && burst.DropPercent == 50,
            "large health values avoid multiplication overflow");
        burst.Reset();
        check(!burst.Threatened && burst.DropPercent == 0 && !burst.Sample(6002, 1, uint.MaxValue),
            "explicit reset clears both threat and history");
    }

    private static void GuardFallback(Action<bool, string> check)
    {
        var burst = new PvpBurstTracker();
        check(!burst.Sample(0, 26, 100) && !CanGuard(26, 100, 25, []), "no early Guard at stable 26 percent");
        check(!burst.Sample(100, 25, 100) && CanGuard(25, 100, 25, []), "25 percent fallback without burst");
        burst.Sample(200, 90, 100);
        check(burst.Sample(300, 50, 100) && GuardAllowed([]) && !CanGuard(50, 100, 25, []),
            "burst can request Guard above the ordinary fallback");
        check(Incapacitated([1343]) && NeedsPurify(2000, [1343]) && Incapacitated([3024]) &&
            !NeedsPurify(2000, [3024]) && !Incapacitated([3248]), "Purify first, resume after Stun or Seduced");
        foreach (var status in new uint[] { 1343, 3024, 3021, 3054, 3673 })
            check(!GuardAllowed([status]) && !CanGuard(1, 100, 25, [status]),
                $"status {status} prevents both burst and fallback Guard");
    }
}
