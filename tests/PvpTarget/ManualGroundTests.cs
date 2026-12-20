using System.Numerics;
using static LocalToolkit.PvpSummonerPolicy;
using Tower = LocalToolkit.PvpTurretPolicy;

internal static class ManualGroundTests
{
    internal static void Run()
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("FAIL manual ground " + label);
        }

        static Vector3 P(float x) => new(x, 0, 0);
        Vector3[] foes = [P(-23), P(-22), P(-21), P(-20), P(20), P(21), P(22)];
        foreach (var action in new[] { Bahamut, Comet })
        {
            var limit = action == Bahamut;
            var normal = PickGround(default, foes, [], true, limit, true);
            Check(normal.Action == action && normal.Count == 4 && normal.Point.X < 0,
                $"{action} prefers the larger group by default");
            var manual = PickGround(default, foes, [], true, limit, true, foes.AsSpan(0, 4), preferredEnemy: P(20));
            Check(manual.Action == action && manual.Count == 3 && manual.Point == P(21),
                $"{action} prefers the selected group and still minimizes spread");
            Check(PickGround(default, foes.AsSpan(0, 6), [], true, limit, true, preferredEnemy: P(20)) == normal,
                $"{action} keeps the minimum when only two can be hit around the selection");
            Check(PickGround(default, foes, [], true, limit, true, preferredEnemy: P(19)) == normal,
                $"{action} ignores a nearby target outside the eligible list");
        }

        Vector3[] wounded = [P(19), P(21), P(-23), P(-22), P(-21)];
        var rescue = PickGround(default, foes, wounded, true, true, true, preferredEnemy: P(20));
        Check(rescue.Action == Phoenix && rescue.Count == 3 && rescue.Point.X < 0,
            "enemy selection neither displaces rescue nor changes its location");
        var ally = PickGround(default, [], wounded, true, true, false, rescueOnly: true, preferredAlly: P(19));
        Check(ally.Action == Phoenix && ally.Count == 2 && ally.Point == P(20),
            "prefer the selected wounded ally, even in rescue-only mode");
        Check(PickGround(default, foes, wounded.AsSpan(1), true, true, false, preferredAlly: P(21)) == rescue,
            "one selected wounded ally cannot lower the rescue threshold");
        Check(PickGround(default, [P(-20)], wounded, false, true, true, duel: true,
            preferredEnemy: P(20), preferredAlly: P(19)) is { Action: Bahamut, Count: 1 } duel && duel.Point == P(-20),
            "duel uses only the opponent");

        var primary = new Tower.Contact(P(-8), default, true);
        Tower.Contact[] contacts = [primary, new(P(11), default), new(P(13), default)];
        Check(Tower.TryPick(default, contacts, [], P(12), out var normalAim, requirePrimary: false) &&
            Tower.Covers(normalAim, P(12)) && !Tower.Covers(normalAim, primary.Position),
            "the contested crystal wins without a primary requirement");
        Check(Tower.TryPick(default, contacts, [], P(12), out var aim, requirePrimary: true) &&
            Tower.Covers(aim, primary.Position), "the point must cover the selected enemy");
        Check(!Tower.TryPick(default, contacts.AsSpan(1), [], P(12), out _, requirePrimary: true),
            "a missing primary prevents deployment");
        contacts[0] = primary with { Velocity = P(-6) };
        Check(!Tower.TryPick(default, contacts, [], P(12), out _, requirePrimary: true),
            "a selected runner cannot bypass the engagement checks or redirect deployment to the crystal");
    }
}
