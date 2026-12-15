using LocalToolkit;
using static LocalToolkit.PvpPaladinPolicy;

internal static class PaladinTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(Step(0, 0, []) == Fast && Step(Fast, 12, []) == Riot && Step(Riot, 1, []) == Royal &&
            Step(Royal, 12, []) == Fast, "PLD manual and automatic combo continuity");
        foreach (var left in new[] { float.NaN, float.PositiveInfinity, -1f, 0f })
            check(Step(Fast, left, []) == Fast, "expired PLD chain");
        check(Step(Fast, 10, [2015]) == Atonement && Step(0, 0, [4281]) == Supplication &&
            Step(Riot, 1, [4282]) == Sepulchre, "PLD transformed combo wins");
        foreach (var id in new uint[] { 0, 1_000_000, 1_000_004, 29068, 29402, Guardian, 43245 })
            check(!Recommendation(id) && !Attack(id), $"PLD ignores unavailable button {id}");
        foreach (var id in new uint[] { Intervene, Sheltron, Phalanx, Rampart })
            check(Recommendation(id) && !Attack(id), $"PLD preserves manual and survival actions {id}");

        check(FullGuard([3054]) && !FullGuard([3054, 3673]) && !FullGuard([3673]) && !FullGuard([]),
            "distinguish full and weakened Guard");
        foreach (var id in new uint[] { Faith, Truth, Valor, Confiteor, Holy, Atonement, Supplication, Sepulchre })
            check(PreferExposed(id, false, [3054]) && !PreferExposed(id, true, [3054]) &&
                !PreferExposed(id, false, [3054, 3673]) && !PreferExposed(id, false, []),
                $"PLD checks exposed alternatives without overriding preferred targets {id}");
        check(!PreferExposed(Smite, false, [3054]), "Shield Smite can weaken Guard");

        // Confiteor confirmation and next weaponskill offsets in the Red Sands replay.
        const long sent = 10000;
        foreach (var (ack, next) in new[] { (942,2475), (970,2452), (1004,2454), (1012,2466), (958,2452) })
            check(Recovering(sent, sent + ack, sent + next), "delay next GCD at observed 582 timings");
        foreach (var (ack, next) in new[] { (526,2427), (150,3485), (384,4351), (285,2454), (109,3974), (524,2461), (118,2447) })
            check(!Recovering(sent, sent + ack, sent + next), "keep observed successful GCD timings");
        check(!Recovering(0, 1000, 2500) && !Recovering(sent, 0, sent + 2500) &&
            !Recovering(sent, sent - 100, sent + 2500) && !Recovering(sent, sent + 2600, sent + 2500) &&
            !Recovering(sent, sent + 799, sent + 2500) && Recovering(sent, sent + 800, sent + 3199) &&
            !Recovering(sent, sent + 800, sent + 3200) && !Recovering(sent, sent + 3000, sent + 3400),
            "bounded recovery requires a matching slow reply");

        var all = new Options(true, true, true, true, true);
        Span<uint> order = stackalloc uint[6];
        check(Order(order, all, Truth, Imperator, Atonement, true, 0, true, recovering: true) == 1 &&
            order[0] == Imperator && Order(order, all, Truth, Confiteor, Atonement, true, 0, true, recovering: true) == 0 &&
            Order(order, all, Truth, Imperator, Atonement, true, .3f, true, recovering: true) == 0,
            "slow Confiteor holds only GCD actions and preserves real weave checks");
        foreach (var blade in new uint[] { Faith, Truth, Valor })
        {
            var n = Order(order, all, blade, Confiteor, Atonement, true, 0, true);
            check(order[..n].SequenceEqual([blade, Confiteor, Smite, Atonement, Holy]),
                "Phalanx follow-ups and Confiteor precede normal attacks");
        }
        foreach (var step in new uint[] { Fast, Riot, Royal, Atonement, Supplication, Sepulchre })
        {
            var n = Order(order, all, Phalanx, Imperator, step, true, 0, false);
            check(order[..n].SequenceEqual([Smite, Imperator, step]), $"full HP or Holy threshold {step}");
            n = Order(order, default, Valor, Confiteor, step, true, 0, true);
            check(order[..n].SequenceEqual([step]), $"disabled optional presets {step}");
        }
        check(Order(order, all, Phalanx, Imperator, Riot, true, 1, true) == 1 && order[0] == Imperator &&
            Order(order, all, Phalanx, Imperator, Riot, true, .3f, true) == 0, "ability weave window");
        var count = Order(order, all, Phalanx, Imperator, Fast, false, 0, true);
        check(order[..count].SequenceEqual([Imperator, Holy, Fast]), "25y alternatives before melee opener");
        check(HealWithHoly(54000, 60000, 6000) && !HealWithHoly(54001, 60000, 6000) &&
            HealWithHoly(60000, 60000, 0) && !HealWithHoly(61000, 60000, 0) &&
            !HealWithHoly(40000, 60000, -1), "Holy Spirit uses actual missing HP");
        check(ProtectAlly(50, 100, 225, []) && !ProtectAlly(51, 100, 225, []) &&
            !ProtectAlly(0, 100, 0, []) && !ProtectAlly(50, 100, 226, []) &&
            !ProtectAlly(50, 100, 0, [3210]) && !ProtectAlly(50, 100, 0, [1302]),
            "Phalanx counts nearby living allies without immunity or Phalanx");
        check(UsePhalanx(40, 100, 0, 3000, 3000, []) && UsePhalanx(100, 100, 2, 3000, 3000, []) &&
            !UsePhalanx(41, 100, 1, 3000, 3000, []) && !UsePhalanx(40, 100, 2, 0, 0, []) &&
            !UsePhalanx(10, 100, 1, 2999, 3000, []) && !UsePhalanx(0, 100, 2, 3000, 3000, []),
            "Phalanx depends on current health and full gauge");
        foreach (var buff in new uint[] { Hallowed, 3250, 1343, 3024 })
            check(!UsePhalanx(10,100,2,3000,3000,[buff]), $"no repeated or disabled Phalanx {buff}");
        check(!UsePhalanx(20,100,1,2900,3000,[]) && PvpAbilityPolicy.CanGuard(20,100,25,[]),
            "guard remains possible without gauge");
    }
}
