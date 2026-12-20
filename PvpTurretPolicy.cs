using System.Numerics;

namespace LocalToolkit;

internal static class PvpTurretPolicy
{
    internal const uint CrystalBase = 14470, CrystalName = 11350;
    internal const float Radius = 5;
    internal const int Range = 25;

    // Cast range constrains the center, not the players caught by the pulse.
    internal static bool InSample(Vector3 origin, Vector3 position, int placement = Range)
    {
        var sampleRange = Math.Clamp(placement, 1, Range) + Radius;
        return Vector3.DistanceSquared(origin, position) <= sampleRange * sampleRange;
    }

    // Both normal and custom variants. Wolves' Den and Frontline have no tactical crystal.
    internal static bool CrystalMap(uint zone) => zone is
        1032 or 1033 or 1034 or 1058 or 1059 or 1060 or 1116 or 1117 or 1138 or 1139 or
        1293 or 1294 or 1357 or 1358;

    internal readonly record struct Contact(Vector3 Position, Vector3 Velocity, bool Primary = false)
    {
        // The first pulse lands about 3 s after deployment. Do not extrapolate a
        // full sprint that far. A recent dash gives no reliable heading.
        internal Vector3 Forecast => Velocity.LengthSquared() > 100 ? Position :
            Position + Velocity * Math.Min(1.5f, 6 / Math.Max(1, Velocity.Length()));
    }

    internal static Vector3 Velocity(Vector3 position, Vector3 previous, long elapsed) =>
        elapsed is < 250 or > 1500 ? default :
            ((position - previous) with { Y = 0 }) * (1000f / elapsed);

    private static float Distance(Vector3 a, Vector3 b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    internal static bool Covers(Vector3 center, Vector3 point) =>
        Math.Abs(center.Y - point.Y) <= 2 && Distance(center, point) <= Radius;

    // Candidates are local to occupied ground. A nearby ally can make a
    // stationary duel worthwhile, but allies alone never authorize deployment.
    internal static bool TryPick(Vector3 origin, ReadOnlySpan<Contact> enemies, ReadOnlySpan<Vector3> allies,
        Vector3? crystal, out Vector3 point, bool requirePrimary = false, int placement = Range)
    {
        point = default;
        if (enemies.IsEmpty || !float.IsFinite(origin.LengthSquared())) return false;
        placement = Math.Clamp(placement, 1, Range);
        var best = 0f;
        if (crystal is { } objective)
            Consider(objective, origin, enemies, allies, crystal, placement, requirePrimary, ref best, ref point);
        for (var i = 0; i < enemies.Length; i++)
        {
            var a = enemies[i];
            if (!InSample(origin, a.Position, placement)) continue;
            Consider(a.Position, origin, enemies, allies, crystal, placement, requirePrimary, ref best, ref point);
            if (crystal is { } goal && Vector3.DistanceSquared(goal, a.Position) <= 4 * Radius * Radius)
                Consider((a.Position + goal) / 2, origin, enemies, allies, crystal, placement,
                    requirePrimary, ref best, ref point);
            // A short lead keeps the initial center inside a moving group.
            Consider((a.Position + a.Forecast) / 2, origin, enemies, allies, crystal, placement,
                requirePrimary, ref best, ref point);
            for (var j = 0; j < i; j++)
            {
                var b = enemies[j];
                if (InSample(origin, b.Position, placement) &&
                    Vector3.DistanceSquared(a.Position, b.Position) <= 4 * Radius * Radius)
                    Consider((a.Position + b.Position) / 2, origin, enemies, allies, crystal, placement,
                        requirePrimary, ref best, ref point);
            }
        }
        return best > 0;
    }

    private static void Consider(Vector3 p, Vector3 origin, ReadOnlySpan<Contact> enemies,
        ReadOnlySpan<Vector3> allies, Vector3? crystal, int placement, bool requirePrimary, ref float best, ref Vector3 point)
    {
        var range = Vector3.Distance(origin, p);
        if (!float.IsFinite(range) || range > placement + Radius) return;
        // Aim just inside cast range when the edge of the group is reachable.
        if (range > placement) p = origin + (p - origin) * ((placement - .2f) / range);
        var onCrystal = crystal is { } objective && Covers(p, objective);
        var current = 0;
        var likely = 0;
        var stable = false;
        var direct = false;
        var staying = false;
        var coversPrimary = false;
        var score = 0f;
        foreach (var actor in enemies)
        {
            if (!InSample(origin, actor.Position, placement) || !float.IsFinite(actor.Velocity.LengthSquared())) continue;
            var present = Covers(p, actor.Position);
            var future = actor.Velocity.LengthSquared() <= 100 && Covers(p, actor.Forecast);
            if (present)
            {
                current++;
                direct |= Vector3.DistanceSquared(origin, actor.Position) <= placement * placement;
                staying |= future;
                score += 5 + (Radius - Distance(p, actor.Position)) * .35f;
                if (actor.Primary)
                {
                    coversPrimary = true;
                    score += .5f;
                }
                if (actor.Velocity.LengthSquared() <= 4) stable = true;
            }
            if (future)
            {
                likely++;
                score += 10 + (Radius - Distance(p, actor.Forecast)) * .6f;
            }
        }
        if (requirePrimary && !coversPrimary) return;
        if (current == 0 || (likely == 0 && !onCrystal)) return;
        var support = Covers(p, origin);
        var shields = support ? 1 : 0;
        foreach (var ally in allies)
        {
            if (Covers(p, ally)) shields++;
            if (Vector3.DistanceSquared(p, ally) <= 8 * 8) support = true;
        }
        // If the pulse only clips distant enemies, require someone to remain
        // inside it and evidence of an engagement. Do not follow a lone runner.
        if (!direct && (!staying || (current == 1 && !(onCrystal && stable)))) return;
        // Save the cooldown for the next engagement rather than chase a
        // solitary runner or sacrifice it on a remote duel away from the payload.
        if (!onCrystal && current == 1 && likely <= 1 &&
            (!stable || (crystal.HasValue && !support && Vector3.DistanceSquared(p, origin) > 12 * 12))) return;
        if (onCrystal) score += 12 + (Radius - Distance(p, crystal!.Value)) * .45f;
        score += Math.Min(shields, 4);
        if (score <= best) return;
        best = score;
        point = p;
    }
}
