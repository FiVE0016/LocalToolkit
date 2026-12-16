using System.Numerics;
using LocalToolkit;

internal static class RadarLayoutTests
{
    internal static void Run(Action<bool, string> check)
    {
        static bool Near(Vector2 a, Vector2 b) => Vector2.Distance(a, b) < .001f;
        var north = -Vector2.UnitY;
        var east = Vector2.UnitX;
        foreach (var (degrees, forward, right) in new[]
                 { (0, north, east), (90, east, -north), (180, -north, -east), (270, -east, north) })
        {
            var axes = RadarAxes.From(degrees, default);
            check(Near(axes.Screen(forward), north) && Near(axes.Screen(right), east),
                $"radar {degrees} degrees puts the requested bearing up without mirroring");
            check(Near(axes.Heading(0), axes.Screen(-north)) && Near(axes.Heading(MathF.PI / 2), axes.Screen(east)),
                $"player heading and contacts share the {degrees} degree rotation");
        }
        var angled = new Vector2(3, -4);
        foreach (var degrees in new[] { 36.8699f, 396.8699f, -323.1301f })
            check(Near(RadarAxes.From(degrees, default).Screen(angled), 5 * north),
                $"arbitrary bearing {degrees} wraps and preserves distance");
        var camera = RadarAxes.From(180, angled);
        check(Near(camera.Screen(angled), 5 * north) && Near(camera.Screen(new(4, 3)), 5 * east),
            "camera overrides the fixed bearing and is normalized");
        foreach (var invalid in new[] { Vector2.Zero, new Vector2(.0001f, 0), new Vector2(float.NaN, 1),
                     new Vector2(0, float.PositiveInfinity) })
            check(Near(RadarAxes.From(90, invalid).Forward, east), "invalid camera falls back to fixed angle");
        check(Near(RadarAxes.From(float.NaN, default).Forward, north), "invalid fixed angle defaults to north");

        var offset = new Vector2(-1920, 48);
        var area = new Vector2(1920, 1080);
        const float em = 10;
        PvpRadarLayout Layout(int size, bool danger = true, bool retreat = true)
        {
            check(PvpRadarLayout.Create(offset, area, em, size, true, true, danger, retreat, out var layout),
                $"radar layout fits a desktop at {size}%");
            return layout;
        }
        var normal = Layout(100);
        var small = Layout(50);
        var large = Layout(250);
        check(MathF.Abs(small.Radius * 2 - normal.Radius) < .001f &&
            MathF.Abs(large.Radius - normal.Radius * 2.5f) < .001f &&
            Layout(-1) == small && Layout(999) == large, "zoom scales proportionally and clamps at both limits");
        var prior = new Vector2(23.7f, 78.25f);
        foreach (var layout in new[] { small, normal, large })
        {
            var pos = layout.Origin(prior.X, prior.Y);
            check(Near(layout.Percentages(pos, default), prior), "fractional drag coordinates survive resizing");
            // The old anchors still work for users who have already positioned their radar.
            check(Near(layout.Origin(0, 0), offset + new Vector2(em)) &&
                Near(layout.Origin(100, 100) + new Vector2(layout.Width, layout.BaseHeight + 2 * layout.Line),
                    offset + area - new Vector2(em)), "existing positions survive the free placement upgrade");
            var mapCenter = new Vector2(layout.Width / 2, .55f * em + layout.Line + layout.Radius);
            foreach (var point in new[] { offset, offset + new Vector2(area.X, 0), offset + new Vector2(0, area.Y),
                offset + area, offset - area, offset + 2 * area })
            {
                var target = point - mapCenter;
                var coords = layout.Percentages(target, prior);
                check(Near(layout.Origin(coords.X, coords.Y), target),
                    "radar center can reach all four screen corners and move fully offscreen");
            }
            var outside = layout.Percentages(offset + new Vector2(-20, area.Y + 50), prior);
            check(outside.X < 0 && outside.Y > 100, "offscreen coordinates are not clamped on drag");
            check(Near(layout.Percentages(layout.Origin(-30.6f, 142.3f), default), new(-30.6f, 142.3f)),
                "direct entry and drawing use the same unrestricted position");
        }
        check(Near(normal.Origin(float.NaN, float.PositiveInfinity), normal.Origin(100, 45)),
            "invalid stored coordinates return to the default anchor");
        check(Near(normal.Percentages(new(float.NegativeInfinity, float.NaN), prior), prior),
            "invalid mouse position preserves prior coordinates");
        check(MathF.Abs(Layout(100, false, false).Travel.Y - normal.Travel.Y - 2 * normal.Line) < .001f &&
            MathF.Abs(Layout(100, false).Travel.Y - normal.Travel.Y - normal.Line) < .001f,
            "each enabled warning reserves exactly one row");
        foreach (var tiny in new[] { new Vector2(135, 160), new Vector2(134, 500), new Vector2(500, 136) })
        {
            var target = offset - new Vector2(100, 200);
            check(PvpRadarLayout.Create(offset, tiny, em, 250, true, true, true, true, out var tight) &&
                tight.Radius == large.Radius && tight.Travel.X > 0 && tight.Travel.Y > 0,
                "a map larger than the viewport keeps its zoom and both axes movable");
            var coords = tight.Percentages(target, prior);
            check(Near(tight.Origin(coords.X, coords.Y), target), "oversized radar can be dragged offscreen and restored");
            check(Near(tight.Origin(50, 50) + new Vector2(tight.Width, tight.BaseHeight + 2 * tight.Line) / 2, offset + tiny / 2),
                "recenter always brings a large overlay back");
        }
        foreach (var invalid in new[] { new Vector2(float.NaN, 500), Vector2.Zero, new Vector2(100, -1) })
            check(!PvpRadarLayout.Create(offset, invalid, em, 100, true, true, true, true, out _),
                "skip drawing when the viewport is unavailable");
    }
}
