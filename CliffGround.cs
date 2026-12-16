using System.Numerics;

namespace LocalToolkit;

// A ray miss by itself cannot distinguish an edge from a loading scene or a mesh seam.
internal enum GroundSample { Unknown, Underfoot, Surface, Empty }

internal static class CliffGround
{
    // CN ContentType. The multi-level maps use explicit floor transitions instead.
    internal static bool Eligible(uint zone, uint mappedZone, uint type) =>
        zone != 0 && zone == mappedZone && zone != OzmaFloor.Territory && !ShinryuFloor.IsShinryu(zone) &&
        type is 4 or 5 or 28 or 37 or 39;

    internal static GroundSample Classify(float heightDelta) =>
        !float.IsFinite(heightDelta) ? GroundSample.Unknown :
        MathF.Abs(heightDelta) <= .25f ? GroundSample.Underfoot : GroundSample.Surface;

    internal static bool WouldDrop(Vector2 from, Vector2 to, float y, Func<Vector3, GroundSample> sample, bool walking = false)
    {
        var delta = to - from;
        var d2 = delta.LengthSquared();
        if (!float.IsFinite(y) || !float.IsFinite(d2) || d2 is < .0001f or > 35 * 35) return false;

        // Common case costs one ray. Only investigate further if the destination has no support.
        var end = new Vector3(to.X, y, to.Y);
        if (sample(end) != GroundSample.Empty ||
            sample(new(from.X, y, from.Y)) != GroundSample.Underfoot) return false;
        var heading = new Vector3(delta.X, 0, delta.Y) / MathF.Sqrt(d2);
        var side = new Vector3(-heading.Z, 0, heading.X) * .08f;
        var left = sample(end + side);
        var right = sample(end - side);
        if (left == GroundSample.Unknown || right == GroundSample.Unknown) return false;
        if (!walking) return left == GroundSample.Empty && right == GroundSample.Empty;
        // Glancing approaches can keep one flank on solid ground until the center has
        // already fallen. Check further along the input as well to rule out narrow seams.
        return (left == GroundSample.Empty || right == GroundSample.Empty) &&
            sample(end + heading * .12f) == GroundSample.Empty;
    }
}
