using System.Numerics;
using static LocalToolkit.PvpTurretPolicy;

internal static class TurretTests
{
    public static void Run()
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("FAIL turret " + label);
        }
        static Vector3 P(float x, float z = 0, float y = 0) => new(x, y, z);
        static Contact Enemy(float x, float z = 0, float speed = 0) => new(P(x, z), P(speed));
        var origin = Vector3.Zero;
        foreach (uint zone in new uint[] { 1032, 1033, 1034, 1058, 1059, 1060, 1116, 1117, 1138, 1139, 1293, 1294, 1357, 1358 })
            Check(CrystalMap(zone), $"Crystal Conflict map {zone}");
        foreach (uint zone in new uint[] { 0, 149, 250, 376, 729, 1273, 1313, 1359 })
            Check(!CrystalMap(zone), $"no objective on map {zone}");

        Check(Covers(origin, P(3, 4)) && !Covers(origin, P(3, 4.01f)), "five metre pulse");
        Check(!Covers(origin, P(0, 0, 3)), "exclude other floor");
        Check(Velocity(P(3, 4, 3), P(1, 3), 500) == P(4, 2), "horizontal metres per second");
        Check(Velocity(P(10), origin, 1501) == origin && Velocity(P(10), origin, 0) == origin,
            "ignore stale or duplicate movement samples");
        Check(Enemy(0, speed: 6).Forecast == P(6) && Enemy(0, speed: 30).Forecast == origin,
            "bound prediction and ignore dash heading");

        Check(!TryPick(origin, [], [P(5)], P(5), out _), "allies and empty objective never cause deployment");
        Check(!TryPick(P(float.NaN), [Enemy(2)], [], null, out _), "invalid player position");
        Check(!TryPick(origin, [Enemy(float.NaN)], [], P(2), out _), "invalid hostile position");
        Check(!TryPick(origin, [Enemy(2, speed: float.PositiveInfinity)], [], null, out _), "invalid velocity");
        Check(TryPick(origin, [Enemy(25)], [], null, out var p) && p == P(25), "range boundary");
        Check(InSample(origin, P(25.01f)) && InSample(origin, P(18, 24)), "sample through the full pulse radius");
        Check(!InSample(origin, P(30.01f)) && !InSample(origin, P(30, 0, 1)) &&
            !InSample(origin, P(float.NaN)), "reject nonfinite and over-range contacts in three dimensions");
        Check(!TryPick(origin, [Enemy(30.1f)], [], P(40), out _), "cannot reach group or objective");
        Check(!TryPick(origin, [Enemy(28)], [P(25)], null, out _), "no isolated distant target");
        Check(!TryPick(origin, [Enemy(28, speed: 5)], [], P(28), out _), "do not chase a runner off the objective");
        Check(!TryPick(origin, [Enemy(28, speed: 6), Enemy(29, speed: 5)], [], P(27), out _),
            "skip retreating group outside cast range");
        Check(TryPick(origin, [Enemy(28, -1), Enemy(28, 1)], [], null, out p) && p.Length() <= 25 &&
            Covers(p, P(28, -1)) && Covers(p, P(28, 1)), "cast inside range to cover a group beyond it");
        Check(TryPick(origin, [Enemy(28)], [], P(28), out p) && p.Length() <= 25 && Covers(p, P(28)),
            "reachable edge of a defended crystal");
        Check(!TryPick(origin, [Enemy(29.99f)], [], P(30), out _), "no deployment beyond the reachable pulse edge");
        Check(TryPick(origin, [Enemy(24)], [], P(26), out p) && p.Length() <= 25 && Covers(p, P(24)),
            "objective edge only inside cast range");
        Check(!TryPick(origin, [Enemy(6, speed: 6)], [P(6)], null, out _), "do not chase a lone sprinter");
        Check(!TryPick(origin, [Enemy(18)], [], P(-30), out _), "isolated enemy far from the fight");
        Check(TryPick(origin, [Enemy(18)], [P(17)], P(-30), out p) && Covers(p, P(18)),
            "ally engaged with stationary opponent");
        Check(TryPick(origin, [Enemy(6)], [], null, out p) && p == P(6), "stationary duel without a crystal");
        Check(TryPick(origin, [Enemy(-8), Enemy(12)], [], P(12), out p) && Covers(p, P(12)),
            "contested objective beats an unrelated duel");
        Check(TryPick(origin, [Enemy(-8), Enemy(12, -4), Enemy(12, 4)], [P(-8)], null, out p)
            && Covers(p, P(12, -4)) && Covers(p, P(12, 4)), "cover separated pair instead of ally shield");
        Check(TryPick(origin, [Enemy(5, speed: 4), Enemy(6, speed: 4)], [], null, out p)
            && p.X > 6 && Covers(p, P(6)), "lead a moving group without vacating it");
        Check(TryPick(origin, [Enemy(10), Enemy(15)], [], P(-8), out p) && Covers(p, P(10)) &&
            Covers(p, P(15)) && !Covers(p, P(-8)), "unoccupied crystal never wins");

        // Relative positions from the December 16 fight. The original isolated
        // turret hit nobody after the opposing summoner left with Crimson Cyclone.
        Check(!TryPick(origin, [new(P(-9.75f, -9.46f), P(4.5f))], [], P(-.8f, 46.6f), out _),
            "defer isolated moving target away from objective");
        Check(TryPick(origin, [Enemy(-18.7f, -9.9f), Enemy(-21.9f, -9)], [], P(-19.3f, -10.4f), out p)
            && Covers(p, P(-18.7f, -9.9f)) && Covers(p, P(-21.9f, -9)) && Covers(p, P(-19.3f, -10.4f)),
            "keep both defenders and crystal in range");

        // Clockwork Castletown. The original scan only included the closest
        // enemy, missing two opponents around the objective at 26–28 metres.
        var caster = P(-32.8f, 3.8f);
        var crystal = P(-28.5f, 30, .5f);
        var front = new Contact(P(-31.1f, 20.4f), default, true);
        var west = new Contact(P(-34.3f, 30.2f), P(4.9f, 3.2f));
        var east = new Contact(P(-26.8f, 31.2f), P(-4.6f, .2f));
        Check(TryPick(caster, [front, west, east], [], crystal, out p) &&
            Vector3.Distance(caster, p) <= 25 && Covers(p, west.Position) && Covers(p, east.Position) &&
            Covers(p, crystal), "reach both distant defenders while keeping deployment in range");
    }
}
