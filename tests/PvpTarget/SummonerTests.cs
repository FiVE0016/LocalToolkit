using System.Numerics;
using LocalToolkit;
using static LocalToolkit.PvpSummonerPolicy;
using Rank = LocalToolkit.PvpTargetPolicy.Rank;

internal static class SummonerTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(SkipDash(Job, Cyclone, true) && !SkipDash(Job, Cyclone, false) &&
            !SkipDash(31, Cyclone, true) && !SkipDash(Job, Strike, true), "only replace automatic SMN dash");
        foreach (var id in new uint[] { 0, 1_000_000, 1_000_004, Cyclone, Strike, 29673, 29678, 29675, 29676,
            29680, 29681, 43252, Necrotize, Deathflare, Purgatory })
            check(!Basic(id) && Next(id, true, true) == 0, $"reject non-basic fallback {id}");
        foreach (var id in new uint[] { Ruin, Astral, Fountain })
            check(Next(id, true, true) == Mountain && Next(id, true, false) == Mountain &&
                Next(id, false, true) == Slipstream && Next(id, false, false) == id,
                $"summoner spell order for {id}");
        check(Next(RuinIV, true, true) == RuinIV, "preserve an expiring Further Ruin");
        foreach (var effect in new uint[] { 3054, 3673, 4096, 3039, 1302 })
            check(Protected([effect]), $"Wrath Further Ruin protection {effect}");
        check(!Protected([]) && !Protected([3224, 3228, 3229]), "normal summoner target");

        Vector3[] enemies = [Vector3.Zero, new(3,0,4), new(10,0,0), new(11,0,0)];
        check(Coverage(Slipstream, 30000, Vector3.Zero, enemies) == 3, "10y range includes edge");
        foreach (var id in new uint[] { RuinIV, Deathflare, Purgatory })
            check(Coverage(id, 30000, Vector3.Zero, enemies) == 2, $"5y splash {id}");
        check(Coverage(Mountain, 1000, Vector3.Zero, enemies) == 0 &&
            Coverage(Ruin, 1000, Vector3.Zero, enemies) == 0, "no circles for cones or single target");
        var cluster = new Rank(45000, false, 15, 1, Coverage: 3);
        var single = new Rank(20000, false, 8, 2, Coverage: 1);
        check(cluster.BetterThan(single, true) && !cluster.BetterThan(single with { Current = true }, true) &&
            !cluster.BetterThan(single with { Focus = 1 }, true), "selection and focus outrank splash");
        check((single with { Hp = 8000, Coverage = Coverage(Slipstream, 8000, Vector3.Zero, enemies) })
            .BetterThan(cluster, false), "plausible finish before group damage");

        foreach (var id in new uint[] { Ruin, Astral, Slipstream })
            check(HoldCast(id, 0, 1500) && HoldCast(id, 249, 1500) && !HoldCast(id, 250, 1500) && !HoldCast(id, 0, 0),
                $"only hold a real cast while moving {id}");
        foreach (var id in new uint[] { RuinIV, Fountain, Strike, Mountain, Necrotize, Purgatory, Deathflare, 29402 })
            check(!HoldCast(id, 0, 1500), $"leave instant skills and other jobs alone {id}");
        check(LimitReady(3000, 3000, []) && !LimitReady(2999, 3000, []) && !LimitReady(0, 0, []) &&
            !LimitReady(3001, 3000, []) &&
            !LimitReady(3000, 3000, [3228]) && !LimitReady(3000, 3000, [3229]), "LB full and not in trance");
        check(NeedsPhoenix(30, 60, []) && !NeedsPhoenix(31, 60, []) && !NeedsPhoenix(0, 60, []) &&
            !NeedsPhoenix(10, 60, [3230]), "count living injured party members without active wings");
        check(Recommendation(Cyclone) && Recommendation(Deathflare) && !Recommendation(1_000_004) &&
            !Recommendation(0) && !Recommendation(29402) && !Recommendation(29676), "SMN Wrath context only");
        foreach (var use in new uint[] { 18, 39 })
        {
            check(CanComet(use, Comet, 0, 80, 100, true), $"equipped Comet {use}");
            check(!CanComet(use, 43291, 0, 100, 100, true) && !CanComet(use, 43259, 0, 100, 100, true) &&
                !CanComet(use, Comet, .1f, 100, 100, true) && !CanComet(use, Comet, 0, 79, 100, true) &&
                !CanComet(use, Comet, 0, 100, 100, false), "role substitution, GCD, safety or HP gate");
        }
        foreach (var use in new uint[] { 0, 1, 28, 37 })
            check(!CanComet(use, Comet, 0, 100, 100, true), "Comet not available outside large maps");

        Vector3[] pack = [new(20,0,0), new(21,0,2), new(26,0,-2)];
        Vector3[] hurt = [new(-5,0,0), new(-29,0,0)];
        var rescue = PickGround(default, pack, hurt, true, true, true);
        check(rescue.Action == Phoenix && rescue.Count == 2 && rescue.Point.X == -17, "rescue before damage");
        check(PickGround(default, pack, hurt.AsSpan(0,1), true, true, true).Action == Bahamut &&
            PickGround(default, pack, [], true, true, false).Action == Bahamut, "no lone rescue, spend full gauge first");
        check(PickGround(default, pack, hurt, true, false, true).Action == Comet &&
            PickGround(default, pack, hurt, false, false, true).Action == 0 &&
            PickGround(default, pack, hurt, true, false, false).Action == 0, "respect both options and duty");
        check(PickGround(default, [], hurt, true, true, true).Action == 0 &&
            PickGround(default, pack.AsSpan(0,1), [], false, true, true).Action == 0, "no opponents or lone targets in ordinary matches");
        var duel = PickGround(default, pack.AsSpan(0, 1), hurt, false, true, true, duel: true);
        check(duel.Action == Bahamut && duel.Count == 1 && duel.Point == pack[0] &&
            Required(Bahamut, false, true) == 1 && Required(Bahamut, false) == 2 && Required(Bahamut, true) == 3,
            "Duel Bahamut uses the opponent alone, ignoring injured spectators");
        check(PickGround(default, [], hurt, false, true, false, duel: true).Action == 0 &&
            PickGround(default, pack, hurt, false, true, false, duel: true).Action == 0 &&
            PickGround(default, pack.AsSpan(0,1), hurt, false, false, true, duel: true).Action == 0 &&
            PickGround(default, pack.AsSpan(0,1), hurt, false, true, false, rescueOnly: true, duel: true).Action == 0,
            "Duel requires one eligible opponent and an available limit, no Phoenix or Comet fallback");
        check(PickGround(default, [new(41,0,0)], [], false, true, false, duel: true) is
                { Action: Bahamut, Count: 1 } distant && distant.Point.Length() <= 30 &&
            PickGround(default, [new(46,0,0)], [], false, true, false, duel: true).Action == 0,
            "Duel Bahamut retains cast and damage range checks");
        check(PickGround(default, [], hurt, true, true, true, rescueOnly: true).Action == Phoenix &&
            PickGround(default, pack, [], true, true, true, rescueOnly: true).Action == 0,
            "No offensive opening cannot block rescue or allow offensive fallback");
        check(PickGround(default, pack.AsSpan(0,2), [], false, true, false).Action == Bahamut &&
            PickGround(default, pack.AsSpan(0,2), [], true, true, true).Action == 0, "duo in CC only");
        check(PickGround(default, [new(20,0,0),new(21,9,0),new(20,0,0)], [], true, true, true).Action == 0,
            "avoid grouping different floors");
        var edge = PickGround(default, [new(37,0,0),new(38,0,0),new(39,0,0)], [], true, false, true);
        check(edge.Action == Comet && edge.Point.Length() < 30 && edge.Count == 3,
            "reachable center can hit players beyond casting range");
        check(PickGround(default, [new(46,0,0),new(47,0,0),new(46,0,0)], [], true, true, true).Action == 0 &&
            PickGround(new(float.NaN,0,0), pack, [], true, true, true).Action == 0, "reject invalid points");
        check(Covered(Comet, new(0,0,0), [new(10,0,0),new(10.1f,0,0),new(float.NaN,0,0)], out _) == 1 &&
            Covered(Phoenix, default, [new(15,0,0),new(15.1f,0,0)], out _) == 1, "floor projection coverage");
    }
}
