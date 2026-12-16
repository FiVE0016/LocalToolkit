using System.Numerics;

namespace LocalToolkit;

internal static class CliffGuardPolicy
{
    // This only governs combat timing. Area, elevation and live floor checks still apply.
    internal static bool AllowsPhase(uint territory, bool inCombat, bool outsideCombat) =>
        inCombat || outsideCombat || territory == OzmaFloor.Territory;

    internal static bool ShouldCheck(bool enabled, bool includeManual, bool manual, bool additive) =>
        enabled && !additive && (!manual || includeManual);

    internal static bool WouldDashOut(CliffArena arena, uint action, Vector2 origin, float rotation,
        Vector2? target, Vector2? ground, Vector2? movement, DashDirection mode = DashDirection.Game,
        float? cameraAzimuth = null, float y = 0, Func<Vector3, GroundSample>? sample = null) =>
        CliffDash.TryDestination(action, origin, rotation, target, ground, movement, out var end, mode, cameraAzimuth) &&
        (UnsafeLanding(arena, origin, end) || sample != null && CliffGround.WouldDrop(origin, end, y, sample));

    internal static bool UnsafeLanding(CliffArena arena, Vector2 origin, Vector2 destination)
    {
        var center = new Vector2(arena.X, arena.Z);
        var from = origin - center;
        var to = destination - center;
        var delta = Vector2.DistanceSquared(origin, destination);
        // Coordinates (0, 0) can be a valid arena center. Only reject zero for ground placeholders in CliffDash.
        if (!float.IsFinite(delta) || delta is <= 0 or > 35 * 35 || arena.Size <= 0 || arena.SizeZ <= 0) return false;
        if (arena.IsOzma) return OzmaFloor.Contains(from) && !OzmaFloor.Contains(to);
        return arena.Circle
            ? from.LengthSquared() <= arena.Size * arena.Size && to.LengthSquared() > arena.Size * arena.Size
            : MathF.Abs(from.X) <= arena.Size && MathF.Abs(from.Y) <= arena.SizeZ &&
              (MathF.Abs(to.X) > arena.Size || MathF.Abs(to.Y) > arena.SizeZ ||
               (ShinryuFloor.InHole(arena.BrokenTiles, to) && !ShinryuFloor.InHole(arena.BrokenTiles, from)));
    }

    // Standard movement is actor-relative. Legacy movement uses the opposite of camera azimuth.
    internal static Vector2 WorldDirection(float left, float forward, float heading)
    {
        var (sin, cos) = MathF.SinCos(heading);
        return new(left * cos + forward * sin, forward * cos - left * sin);
    }

    internal static bool WouldLeave(CliffArena arena, Vector2 position, Vector2 direction, float deltaSeconds,
        float y = 0, Func<Vector3, GroundSample>? sample = null)
    {
        var squared = direction.LengthSquared();
        if (!float.IsFinite(squared) || squared < 1e-6f || !float.IsFinite(deltaSeconds)) return false;
        var p = position - new Vector2(arena.X, arena.Z);
        var radius = arena.Size;
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(radius)) return false;
        // Allow enough room for the next input update at sprint speed. Never turn a boundary
        // into a trap: there is no blocking on the far side of it, or while stepping inward.
        var ahead = Math.Clamp(0.20f + 8f * deltaSeconds, 0.35f, 0.95f);
        var step = direction * (ahead / MathF.Sqrt(squared));
        if (sample != null && CliffGround.WouldDrop(position, position + step, y, sample, walking: true)) return true;
        if (radius <= 0) return false; // Probe-only duty, no static boundary.
        if (arena.IsOzma) return OzmaFloor.Leaves(p, step);
        var next = p + step;
        if (arena.Circle)
        {
            var limit = radius * radius;
            return p.LengthSquared() <= limit && Vector2.Dot(p, step) > 0.0001f && next.LengthSquared() >= limit;
        }
        if (MathF.Abs(p.X) > radius || MathF.Abs(p.Y) > arena.SizeZ) return false;
        if (arena.BrokenTiles != 0 && ShinryuFloor.EntersHole(arena.BrokenTiles, p, step)) return true;
        return (MathF.Abs(step.X) > 0.00001f && MathF.Abs(next.X) >= radius && p.X * step.X > 0) ||
               (MathF.Abs(step.Y) > 0.00001f && MathF.Abs(next.Y) >= arena.SizeZ && p.Y * step.Y > 0);
    }
}
