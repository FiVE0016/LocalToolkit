using System.Numerics;

namespace LocalToolkit;

// A24Ozma.MakeBounds uses a ring plus three platforms, all in the XZ plane.
// Coordinates passed to Contains and Leaves are relative to the centre.
internal static class OzmaFloor
{
    internal const uint Territory = 556;
    internal const uint BossId = 5472;
    private const float Inner = 18.5f, Outer = 25.5f;
    private const float Near = 11.355f, Far = 36.555f, HalfWidth = 5.5f;
    private const float Tolerance = .0001f; // projection and world-coordinate rounding
    internal static readonly CliffArena Arena = new(280, -410, Far, false) { IsOzma = true };
    private static readonly Vector2[] Axes = [Vector2.UnitY, new(.8660254f, -.5f), new(-.8660254f, -.5f)];

    internal static bool IsBoss(uint id, Vector3 p, bool dead) =>
        id == BossId && !dead && MathF.Abs(p.Y + 445.5f) <= 1 &&
        Vector2.DistanceSquared(new(p.X, p.Z), new(Arena.X, Arena.Z)) <= 1;

    internal static bool OnDeck(Vector3 p) =>
        MathF.Abs(p.Y + 444.9f) <= .6f && Contains(new(p.X - Arena.X, p.Z - Arena.Z));

    internal static bool Contains(Vector2 p)
    {
        var r2 = p.LengthSquared();
        if (r2 >= (Inner - Tolerance) * (Inner - Tolerance) &&
            r2 <= (Outer + Tolerance) * (Outer + Tolerance)) return true;
        foreach (var axis in Axes)
        {
            var d = Vector2.Dot(p, axis);
            if (d >= Near - Tolerance && d <= Far + Tolerance &&
                MathF.Abs(Cross(p, axis)) <= HalfWidth + Tolerance) return true;
        }
        return false;
    }

    private static float Cross(Vector2 p, Vector2 axis) => p.X * axis.Y - p.Y * axis.X;

    // Walking looks ahead at most 0.95 units. It can touch at most one of the three
    // widely separated platforms. Clip that part out and check both remaining arcs.
    // A diagonal at a platform corner can start and end on solid floor yet cross a gap.
    internal static bool Leaves(Vector2 p, Vector2 step)
    {
        if (!Contains(p)) return false; // already off the floor, allow recovery
        var end = p + step;
        if (!Contains(end)) return true;
        foreach (var axis in Axes)
        {
            float enter = 0, exit = 1;
            if (!Clip(Vector2.Dot(p, axis), Vector2.Dot(step, axis), Near, Far, ref enter, ref exit) ||
                !Clip(Cross(p, axis), Cross(step, axis), -HalfWidth, HalfWidth, ref enter, ref exit)) continue;
            return (enter > 0 && !RingCovers(p, p + step * enter)) ||
                   (exit < 1 && !RingCovers(p + step * exit, end));
        }
        return !RingCovers(p, end);
    }

    private static bool Clip(float start, float velocity, float min, float max, ref float enter, ref float exit)
    {
        min -= Tolerance;
        max += Tolerance;
        if (MathF.Abs(velocity) < 1e-6f) return start >= min && start <= max;
        var a = (min - start) / velocity;
        var b = (max - start) / velocity;
        enter = MathF.Max(enter, MathF.Min(a, b));
        exit = MathF.Min(exit, MathF.Max(a, b));
        return enter <= exit;
    }

    private static bool RingCovers(Vector2 a, Vector2 b)
    {
        // The outer disc is convex. For the central hole also check the closest interior point.
        const float outer2 = (Outer + Tolerance) * (Outer + Tolerance);
        if (a.LengthSquared() > outer2 || b.LengthSquared() > outer2) return false;
        var v = b - a;
        var t = v.LengthSquared() > 0 ? Math.Clamp(-Vector2.Dot(a, v) / v.LengthSquared(), 0, 1) : 0;
        return (a + t * v).LengthSquared() >= (Inner - Tolerance) * (Inner - Tolerance);
    }
}
