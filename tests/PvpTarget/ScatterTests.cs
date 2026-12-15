using System.Numerics;
using static LocalToolkit.PvpScatterPolicy;

internal static class ScatterTests
{
    public static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Scattergun: " + name);
        }
        static Enemy At(ulong id, float x, float z, double hp = 50000) =>
            new(id, new(x, z), .5f, Math.Max(0, new Vector2(x, z).Length() - 1), hp, 0, false, false);
        static Reason Single(Enemy enemy, Vector2? crystal = null, bool fire = false) =>
            Evaluate(enemy, [enemy], crystal, fire);
        var far = At(1, 13, 0, 20000);
        var near = At(2, 6, 0);
        var close = At(3, 3, 0);
        var bystander = At(4, 3, 1);
        Check(CanAim(0, 0, true, out var face) && !face, "pending turn must not hide a ready shot");
        Check(CanAim(565, 0, false, out face) && face && CanAim(0, 565, false, out face) && face,
            "native facing recheck before shooting");
        Check(!CanAim(565, 0, true, out _) && !CanAim(0, 565, true, out _), "no second turn");
        Check(!CanAim(562, 565, false, out _) && !CanAim(565, 582, false, out _), "blocked line or cooldown");
        Check(Single(far) == Reason.Finish && Single(far with { Hp = 20001 }) == Reason.None, "two-hit boundary");
        Check(Evaluate(far, [far, bystander], null, false) == Reason.None, "second enemy prevents double damage");
        Check(Evaluate(far, [far, bystander with { Guard = true }], null, false) == Reason.None, "Guard still counts");
        Check(Evaluate(far, [far, At(5, -3, 0)], null, false) == Reason.Finish, "behind the cone");
        Check(Evaluate(far, [far, At(5, -.25f, 4)], null, false) == Reason.None, "partial hitbox overlap");
        Check(Evaluate(far with { Hp = 10000, Focus = 2 }, [far, near], null, true) == Reason.Finish,
            "one hit can finish even during Wildfire");
        Check(Single(near) == Reason.Close && Single(near with { Edge = 5.01f }) == Reason.None, "close threshold");
        Check(Single(near with { Focus = 1 }) == Reason.None && Single(near, fire: true) == Reason.None, "avoid disruption");
        Check(Evaluate(near, [near, bystander with { Focus = 1 }], null, false) == Reason.None, "protect ally's target");
        Check(Single(close with { Guard = true, Hp = 1 }) == Reason.None, "skip Guard");
        Check(Single(close with { Steadfast = true }) == Reason.None &&
            Single(close with { Steadfast = true, Hp = 5000 }) == Reason.Finish, "knockback immunity");
        Check(ImmuneToPush([3248]) && ImmuneToPush([4096]) && ImmuneToPush([4477]) &&
            !ImmuneToPush([2018]), "verified anti-knockback statuses");
        var point = new Vector2(8, 0);
        var onPoint = At(6, 10, 0);
        Check(Single(onPoint, point) == Reason.Crystal && Single(onPoint) == Reason.None, "outward push only near crystal");
        Check(Single(near, point) == Reason.None && Single(close, new Vector2(12, 0)) == Reason.None,
            "do not push toward or onto the crystal");
        Check(Single(onPoint with { Focus = 1 }, point) == Reason.None && Single(onPoint, point, true) == Reason.None,
            "crystal does not bypass focus or Wildfire");
        Check(Single(onPoint with { Hp = 5000 }, point) == Reason.Finish, "finish before push");

        // Same-frame offsets from a two-victim shot. The second enemy starts
        // 6.26y out and ends 5.44y out, but passes within 3.03y of the crystal.
        var center = new Vector2(8.83167f, -6.79315f);
        var primary = At(7, 10.50859f, -6.34826f);
        var crossing = At(8, 4.86726f, -1.94556f);
        Check(PushEntersCrystal(crossing.Offset, center) && !PushEntersCrystal(primary.Offset, center),
            "check each victim's path rather than just the landing");
        Check(Single(primary, center) == Reason.Crystal && Single(crossing, center) == Reason.None,
            "block a close shot that would cross the point");
        Check(Evaluate(primary, [primary, crossing], center, false) == Reason.None,
            "outward primary does not justify pushing a second enemy onto the point");
        Check(Evaluate(primary, [primary, crossing with { Guard = true }], center, false) == Reason.Crystal &&
            Evaluate(primary, [primary, crossing with { Steadfast = true }], center, false) == Reason.Crystal,
            "immune bystander cannot be pushed onto the point");
        Check(Evaluate(primary, [primary, crossing with { Hp = 10000 }], center, false) == Reason.Crystal &&
            Single(crossing with { Hp = 20000 }, center) == Reason.Finish, "keep predicted lethal hits");
        Check(!PushEntersCrystal(new(3, 0), new(19, 0)) && !PushEntersCrystal(new(3, 0), new(-3, 0)),
            "beyond the segment or moving away");
        Check(!PushEntersCrystal(new(4, 0), new(10, 5.1f)) && PushEntersCrystal(new(4, 0), new(10, 4.9f)),
            "near miss versus shallow crossing");
        Check(Single(At(9, 5.66f, 1.84f), new Vector2(25.49f, -34.24f)) == Reason.Close,
            "retain the other replay's self-protection shot");
        var safeAngle = At(10, 0, 5);
        var unsafeAngle = At(11, 4, 0);
        var behind = At(12, -4, 0);
        var objective = new Vector2(10, 0);
        Check(Evaluate(safeAngle, [safeAngle, unsafeAngle], objective, false) == Reason.Close &&
            Evaluate(behind, [behind, unsafeAngle], objective, false) == Reason.Close,
            "sideways and rear bystanders do not veto an alternative aim");
        var diagonal = At(13, 3, 5);
        Check(Single(diagonal, objective) == Reason.Close &&
            Evaluate(diagonal, [diagonal, unsafeAngle], objective, false) == Reason.None,
            "bystander is pushed radially, not parallel to the primary aim");
        foreach (var hp in new[] { 0, -1d, double.NaN, double.PositiveInfinity })
            Check(Single(near with { Hp = hp }) == Reason.None, "invalid HP");
        foreach (var distance in new[] { -.1f, 12.01f, float.NaN, float.PositiveInfinity })
            Check(Single(far with { Edge = distance }) == Reason.None, "invalid distance");
        Check(Single(At(8, 0, 0)) == Reason.None && Single(At(9, float.NaN, 0)) == Reason.None, "invalid aim");
        Check(Better(close, Reason.Close, near, Reason.Close, 0), "nearest close threat");
        Check(Better(onPoint, Reason.Crystal, close, Reason.Close, 0), "crystal before generic knockback");
        Check(!Better(far, Reason.Finish, close, Reason.Close, close.Id), "respect current target");
        Check(Better(far, Reason.Finish, onPoint, Reason.Crystal, 0), "finish before nonlethal push");
        Check(!Better(far, Reason.None, default, Reason.None, 0), "do not rank unusable targets");
    }
}
