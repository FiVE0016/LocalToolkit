using System.Numerics;

namespace LocalToolkit;

internal static class PvpScatterPolicy
{
    // CN 29404: 12y frontal cone, 10,000 per hit, two hits only on a lone
    // target. A guaranteed single hit can finish even during allied focus.
    internal const int Range = 12;
    private const float CrystalRadius = 5, Push = 10;
    internal const int Damage = 10_000;
    internal enum Reason { None, Close, Crystal, Finish }
    internal readonly record struct Enemy(ulong Id, Vector2 Offset, float Radius, float Edge,
        double Hp, int Focus, bool Guard, bool Steadfast);

    // A shorter primary search must still see everyone in the native cone.
    internal static bool InScanRange(float edge, int searchRange) =>
        edge >= 0 && edge <= Math.Max(Range, searchRange);

    internal static bool ImmuneToPush(ReadOnlySpan<uint> statuses) =>
        statuses.Contains(3248u) || statuses.Contains(4096u) || statuses.Contains(4235u) ||
        statuses.Contains(4477u) || statuses.Contains(4620u) || statuses.Contains(5176u);

    // The preceding recommendation can already have requested a turn.
    // Allow a shot that passes both checks now, but never request two turns.
    internal static bool CanAim(uint range, uint status, bool turnPending, out bool needsTurn)
    {
        needsTurn = range == 565 || status == 565;
        return range is 0 or 565 && status is 0 or 565 && (!needsTurn || !turnPending);
    }

    // The sheet does not specify the cone's half angle. Count the entire
    // forward half-disc, including hitboxes crossing its edge, conservatively.
    private static bool InFront(Vector2 direction, Enemy other) =>
        other.Edge <= Range && Vector2.Dot(direction, other.Offset) >= -other.Radius;

    // Scattergun's knockback effect uses CN Knockback row 1: 10y,
    // Direction 0 (AwayFromSource). Each victim travels away from the player,
    // not parallel to the aim. Check the whole segment, including a crossing
    // that would end outside again. Terrain and movement after firing can vary.
    internal static bool PushEntersCrystal(Vector2 victim, Vector2 center)
    {
        var from = victim - center;
        var distanceSq = from.LengthSquared();
        if (distanceSq <= CrystalRadius * CrystalRadius ||
            distanceSq > (Push + CrystalRadius) * (Push + CrystalRadius)) return false;
        var length = victim.Length();
        if (!float.IsFinite(length) || length < .01f) return false;
        var direction = victim / length;
        var travel = -Vector2.Dot(from, direction);
        return travel > 0 && (from + direction * MathF.Min(travel, Push)).LengthSquared()
            <= CrystalRadius * CrystalRadius;
    }

    internal static Reason Evaluate(Enemy target, ReadOnlySpan<Enemy> enemies, Vector2? crystal, bool wildfire,
        int searchRange = Range)
    {
        if (target.Id is 0 or 0xE0000000 || target.Guard || !(target.Edge >= 0 && target.Edge <= searchRange) ||
            !double.IsFinite(target.Hp) || target.Hp <= 0) return Reason.None;
        var length = target.Offset.Length();
        if (!float.IsFinite(length) || length < 0.01f) return Reason.None;
        var direction = target.Offset / length;
        var alone = true;
        foreach (var other in enemies)
        {
            if (other.Id == target.Id || !InFront(direction, other)) continue;
            alone = false;
            if (other.Guard || other.Steadfast || other.Hp <= Damage) continue;
            if (other.Focus > 0) return Reason.None;
            // The single-hit estimate above is intentionally broad. For
            // collateral pushes use a narrower estimated 60° half-angle plus
            // hitbox margin, so a different primary can give a clean shot.
            if (crystal is { } objective &&
                Vector2.Dot(direction, other.Offset) + other.Radius >= .5f * other.Offset.Length() &&
                PushEntersCrystal(other.Offset, objective)) return Reason.None;
        }
        if (target.Hp <= (alone ? 2 * Damage : Damage)) return Reason.Finish;
        if (target.Steadfast || target.Focus > 0 || wildfire) return Reason.None;
        if (crystal is { } center)
        {
            // Offsets are relative to the player. A 10y push from the far
            // side clears a 5y circle. Avoid pushing an opponent into it.
            var radial = target.Offset - center;
            if (radial.LengthSquared() <= CrystalRadius * CrystalRadius)
                return Vector2.Dot(radial, direction) >= 0 ? Reason.Crystal : Reason.None;
            if (PushEntersCrystal(target.Offset, center)) return Reason.None;
        }
        return target.Edge <= 5 ? Reason.Close : Reason.None;
    }

    internal static bool Better(Enemy candidate, Reason reason, Enemy best, Reason previous, ulong preferred)
    {
        if (reason == Reason.None || (preferred != 0 && candidate.Id != preferred)) return false;
        if (reason != previous) return reason > previous;
        if (reason == Reason.Finish && candidate.Focus != best.Focus) return candidate.Focus > best.Focus;
        if (reason == Reason.Close && candidate.Edge != best.Edge) return candidate.Edge < best.Edge;
        if (candidate.Hp != best.Hp) return candidate.Hp < best.Hp;
        return candidate.Edge != best.Edge ? candidate.Edge < best.Edge : candidate.Id < best.Id;
    }
}
