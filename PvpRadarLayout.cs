using System.Numerics;

namespace LocalToolkit;

// World +X is east, +Z is south. A bearing is clockwise from geographic north.
internal readonly record struct RadarAxes(Vector2 Forward)
{
    internal static RadarAxes From(float degrees, Vector2 camera)
    {
        var length = camera.LengthSquared();
        if (float.IsFinite(length) && length > .000001f) return new(Vector2.Normalize(camera));
        var a = float.IsFinite(degrees) ? (degrees % 360f) * (MathF.PI / 180f) : 0;
        return new(new(MathF.Sin(a), -MathF.Cos(a)));
    }

    internal Vector2 Screen(Vector2 world) =>
        new(-Forward.Y * world.X + Forward.X * world.Y, -Vector2.Dot(Forward, world));

    internal Vector2 Heading(float yaw) => Screen(new(MathF.Sin(yaw), MathF.Cos(yaw)));
}

internal readonly record struct PvpRadarLayout(Vector2 Start, Vector2 Travel, float Width, float Radius,
    float RadarHeight, float BaseHeight, float Line)
{
    internal static bool Create(Vector2 workPos, Vector2 area, float em, int size, bool radar, bool watch,
        bool danger, bool retreat, out PvpRadarLayout result)
    {
        result = default;
        if (!(em > 0 && float.IsFinite(em) && area.X > 0 && area.Y > 0 &&
              float.IsFinite(workPos.LengthSquared()) && float.IsFinite(area.LengthSquared()))) return false;
        var line = 1.32f * em;
        var extras = .95f * em + (watch ? 2 * line : 0);
        // Reserve warning lines even when inactive so the radar never jumps during combat.
        var reserved = ((danger ? 1 : 0) + (retreat ? 1 : 0)) * line;
        var radius = radar ? 4.2f * em * Math.Clamp(size, 50, 250) / 100 : 0;
        var radarHeight = radar ? line + .55f * em + 2 * radius : 0;
        var baseHeight = extras + radarHeight;
        var width = MathF.Max(11.5f * em, 2 * radius + 4.1f * em);

        // Keep the previous 0% and 100% anchors for existing layouts, but extrapolate in
        // both directions. A map bigger than the screen must still have two movable axes.
        var space = area - new Vector2(width, baseHeight + reserved);
        var travel = Vector2.Max(area * .1f, space - new Vector2(2 * em));
        var start = workPos + .5f * (space - travel);
        result = new(start, travel, width, radius, radarHeight, baseHeight, line);
        return true;
    }

    private static float Coordinate(float value, float fallback) => float.IsFinite(value) ? value : fallback;
    internal Vector2 Origin(float x, float y) =>
        Start + Travel * (new Vector2(Coordinate(x, 100), Coordinate(y, 45)) / 100);

    internal Vector2 Percentages(Vector2 position, Vector2 prior) => new(
        Coordinate(100 * (position.X - Start.X) / Travel.X, prior.X),
        Coordinate(100 * (position.Y - Start.Y) / Travel.Y, prior.Y));
}
