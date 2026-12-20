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

        PvpRadarLayout Styled(RadarStyle style, int size, bool watch = true, bool danger = true,
            bool retreat = true, bool radar = true, Vector2? viewport = null)
        {
            check(PvpRadarLayout.Create(offset, viewport ?? area, em, size, radar, watch, danger, retreat,
                out var layout, style), $"create {style} radar at {size}%");
            return layout;
        }
        static bool Close(float x, float y) => MathF.Abs(x - y) < .001f;
        check(Styled(RadarStyle.Classic, 100) == normal && Styled((RadarStyle)999, 100) == normal,
            "explicit classic and unknown saved styles preserve legacy defaults");
        foreach (var style in new[] { RadarStyle.Side, RadarStyle.Compact })
            check(Styled(style, 100, radar: false) == Styled(RadarStyle.Classic, 100, radar: false),
                "text without a radar uses legacy geometry");
        check(Styled(RadarStyle.Side, 100, false, false, false) ==
            Styled(RadarStyle.Classic, 100, false, false, false), "no empty side panel without extra info");
        check(Styled(RadarStyle.Compact, 100, false, false, false).Style == RadarStyle.Compact,
            "compact can display a standalone dial");

        foreach (var size in new[] { 50, 100, 250 })
        {
            var original = Layout(size);
            check(Near(original.Center, new(original.Width / 2, .55f * em + original.Line + original.Radius)) &&
                original.InfoX == 0 && original.InfoWidth == original.Width &&
                Close(original.InfoY, .45f * em + original.RadarHeight) &&
                Close(original.Height(true, true), original.BaseHeight + 2 * original.Line),
                "classic map center, skill rows and alerts retain their original coordinates");
            var compact = Styled(RadarStyle.Compact, size);
            check(Close(compact.Width, MathF.Max(11.5f * em, 2 * original.Radius + 1.2f * em)) &&
                Close(compact.BaseHeight + compact.Line, original.BaseHeight) &&
                Close(compact.BaseHeight - Styled(RadarStyle.Compact, size, false).BaseHeight, compact.Line),
                "compact reserves one skill row and enough width for text");
            foreach (var style in new[] { RadarStyle.Side, RadarStyle.Compact })
            foreach (var watch in new[] { false, true })
            {
                var layout = Styled(style, size, watch);
                var side = style == RadarStyle.Side;
                var rows = (watch ? (side ? 2 : 1) : 0) + 2;
                var height = layout.Height(true, true);
                check(layout.Style == style && layout.Radius == original.Radius &&
                    layout.Center.X >= 5.25f * em && layout.Center.X - layout.Radius >= .5f * em &&
                    layout.Center.Y - layout.Radius >= 1.8f * em &&
                    layout.Center.Y + layout.Radius + .32f * em <= layout.Height(false, false),
                    "header and retreat arrow fit the draggable map at every zoom");
                check(Close(layout.InfoX + layout.InfoWidth, layout.Width) && layout.InfoY >= .4f * em &&
                    layout.InfoY + rows * layout.Line <= height - .4f * em,
                    "visible bounds contain skill text and both alerts");
                if (side)
                    check(layout.InfoX > 2 * layout.Center.X && layout.InfoWidth >= 12 * em &&
                        Close(layout.InfoY * 2 + rows * layout.Line, height) &&
                        height == layout.Height(false, false) && height == layout.Height(true, false),
                        "side text beside the map stays centered in a fixed drag area");
                else
                    check(layout.InfoX == 0 && layout.InfoY >= layout.Center.Y + layout.Radius + .4f * em &&
                        Close(height - layout.Height(false, true), layout.Line) &&
                        Close(height - layout.Height(false, false), 2 * layout.Line),
                        "compact text clears the circle and only visible alerts extend the drag area");
                check(Near(layout.Origin(100, 100) + new Vector2(layout.Width, height), offset + area - new Vector2(em)),
                    "reserved alert space sets the bottom anchor without moving the radar");
                var tiny = new Vector2(110, 70);
                var tight = Styled(style, size, watch, viewport: tiny);
                var target = offset - tight.Center - tiny;
                var percent = tight.Percentages(target, prior);
                check(tight.Travel.X > 0 && tight.Travel.Y > 0 &&
                    Near(tight.Origin(percent.X, percent.Y), target) &&
                    Near(tight.Origin(50, 50) + new Vector2(layout.Width, height) / 2, offset + tiny / 2),
                    "both styles can leave a tiny viewport and be recentered");
            }
        }
    }
}
