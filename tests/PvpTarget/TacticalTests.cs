using LocalToolkit;
using System.Numerics;
using static LocalToolkit.PvpTacticalPolicy;
using static LocalToolkit.PvpTargetPolicy;

internal static class TacticalTests
{
    internal static void Run(Action<bool, string> check)
    {
        var normal = new Rank(9000, false, 6, 1, Focus: 4);
        var kill = new Rank(3100, false, 8, 2, Lethal: true);
        check(kill.BetterThan(normal, true), "Tactics: secure hit before more focus");
        check(!kill.BetterThan(normal with { Current = true }, true), "Tactics: respect selected");
        check(!kill.BetterThan(normal with { LimitPriority = 2 }, false), "Tactics: limit condition");
        check(!(kill with { Hp = double.PositiveInfinity }).BetterThan(normal, false), "Tactics: no immune kill");
        check((normal with { Window = 1 }).BetterThan(normal, false), "Tactics: exposed window");
        check(!(normal with { Window = 1, Leaving = true }).BetterThan(normal, false), "Tactics: keep moving-target check");
        check(Votes(2, 2) == 2 && Votes(3, 2) == 3 && Votes(0, 1) == 0 &&
            Votes(0, 3) == 3, "Tactics: overlapping team votes");
        check(!(normal with { Window = 1, Hp = 37000 }).BetterThan(normal, false),
            "Tactics: window alone cannot outweigh a low HP target");
        check(PauseEngage(true, true, false, false) && PauseEngage(true, false, false, true) &&
            !PauseEngage(false, true, false, false) && !PauseEngage(true, true, true, false) &&
            !PauseEngage(true, false, false, false), "Tactics: only prevent engaging while withdrawing");
        check(Opportunity(true, 0, 70, false) && !Opportunity(true, 0, 71, false) &&
            Opportunity(false, 2, 100, false) && !Opportunity(true, 2, 50, true) &&
            !Opportunity(true, 2, 0, false), "Tactics: openings and Guard");
        check(!OpeningLimit(29097) && !OpeningLimit(29515) && OpeningLimit(29230), "Tactics: no reckless opening LB");
        check(LimitPriority(29537, false, false, 55) == 0 && LimitPriority(29537, true, false, 55) > 0 &&
            LimitPriority(29515, false, true, 50) == 0 && LimitPriority(29516, false, true, 49) > 0 &&
            LimitPriority(29485, false, true, 90) > 0, "Tactics: own mark, NIN and MNK");
        check(!PvpPaladinPolicy.UsePhalanx(55, 100, 0, 100, 100, []) &&
            PvpPaladinPolicy.UsePhalanx(55, 100, 0, 100, 100, [], true) &&
            !PvpPaladinPolicy.UsePhalanx(56, 100, 0, 100, 100, [], true) &&
            !PvpPaladinPolicy.UsePhalanx(45, 100, 0, 99, 100, [], true) &&
            !PvpPaladinPolicy.UsePhalanx(45, 100, 0, 100, 100, [PvpPaladinPolicy.Hallowed], true),
            "Tactics: PLD preemptive guard keeps gauge and invulnerability checks");
        Vector3[] split = [new(-20, 0, 0), new(-20, 0, 1), new(20, 0, 0), new(20, 0, 2)];
        var normalGround = PvpSummonerPolicy.PickGround(default, split, [], false, true, false);
        var smartGround = PvpSummonerPolicy.PickGround(default, split, [], false, true, false, split.AsSpan(2));
        check(normalGround.Point.X < 0 && smartGround.Point.X > 0 && smartGround.Count == normalGround.Count,
            "Tactics: equal Bahamut coverage favors allied pressure");
        check(PvpSummonerPolicy.PickGround(default, split, split.AsSpan(0, 2), false, true, false, split.AsSpan(2))
            .Action == PvpSummonerPolicy.Phoenix, "Tactics: do not preempt Phoenix rescue");
        Span<uint> actions = [29402, 0, 29403, 29408, 29405];
        OrderBurst(actions, [], 431);
        check(actions.SequenceEqual([29408u, 0u, 29405u, 29402u, 29403u]), "Tactics: stable order, keep unknown positions");
        OrderBurst(actions, [3158u], 431);
        check(actions[0] == 29405 && actions[1] == 0, "Tactics: Drill with Analysis");
    }
}
