using System.Numerics;
using LocalToolkit;
using Smn = LocalToolkit.PvpSummonerPolicy;
using Tower = LocalToolkit.PvpTurretPolicy;

internal static class GroundRangeTests
{
    internal static void Run(Action<bool, string> check)
    {
        static Vector3 P(float x) => new(x, 0, 0);
        var summon = PvpRadarRange.Search(Smn.GroundRange, -5);
        var turret = PvpRadarRange.Search(Tower.Range, -5);
        check(summon == 25 && turret == 20, "same ground offset preserves different native ranges");

        Vector3[] far = [P(37), P(38), P(39)];
        var normal = Smn.PickGround(default, far, [], true, false, true);
        check(normal.Action == Smn.Comet && normal.Point.X is > 29 and < 30 &&
            normal == Smn.PickGround(default, far, [], true, false, true, placement: 35),
            "positive offset keeps the default Comet center inside 30 m");
        check(Smn.PickGround(default, far, [], true, false, true, placement: summon).Action == 0,
            "shorter placement cannot stretch the Comet radius");
        var attack = Smn.PickGround(default, far, [], true, true, true, placement: summon);
        check(attack.Action == Smn.Bahamut && attack.Count == 3 && attack.Point.X is > 24 and < 25,
            "shorter Bahamut center still reaches enemies within its 15 m radius");
        var rescue = Smn.PickGround(default, far, far, true, true, true, placement: summon);
        check(rescue.Action == Smn.Phoenix && rescue.Count == 3 && rescue.Point == attack.Point,
            "Phoenix keeps rescue priority and the same shortened placement limit");
        check(Smn.PickGround(default, [P(41)], [], false, true, false, duel: true, placement: summon).Action == 0,
            "duel Bahamut also observes the shorter range");
        Vector3[] split = [P(-22), P(-21), P(-20), P(-19), P(32), P(33), P(34)];
        var selected = Smn.PickGround(default, split, [], true, false, true, preferredEnemy: P(34), placement: summon);
        check(selected.Action == Smn.Comet && selected.Count == 3 && selected.Point.X is > 24 and < 25,
            "a reachable selected group still wins at the shortened Comet edge");

        Tower.Contact[] distant = [new(P(28), default), new(P(29), default)];
        check(Tower.TryPick(default, distant, [], null, out var native) && native.X is > 24 and < 25 &&
            Tower.TryPick(default, distant, [], null, out var extended, placement: 30) && native == extended &&
            !Tower.InSample(default, P(31), 30), "positive offset keeps native turret reach and sampling");
        check(Tower.InSample(default, P(25), turret) && !Tower.InSample(default, P(25.01f), turret) &&
            !Tower.TryPick(default, distant, [], null, out _, placement: turret),
            "turret samples the shortened center plus its unchanged 5 m pulse");
        Tower.Contact[] group = [new(P(23), default, true), new(P(24), default), new(P(-10), default)];
        check(Tower.TryPick(default, group, [], P(-10), out var aim, requirePrimary: true, placement: turret) &&
            aim.X is > 19 and < 20 && Tower.Covers(aim, P(23)) && Tower.Covers(aim, P(24)),
            "turret stays within the preference while covering the selected pair");
        check(!Tower.TryPick(default, group.AsSpan(0, 1), [], null, out _, placement: turret),
            "a lone enemy outside the shorter direct reach still needs an engagement");
        check(Tower.TryPick(default, [new(P(1), default)], [], null, out var close, placement: 1) && close == P(1),
            "minimum turret range includes the exact boundary");
    }
}
