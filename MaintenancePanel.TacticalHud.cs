using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private const uint RetreatGreen = 0xFF84FF45, RetreatInk = 0xFF181C09;

    internal static void DrawTacticalHud(PvpCombatModule combat)
    {
        var view = combat.Awareness;
        var cfg = combat.Preferences.Current;
        var radar = cfg.PvpRadar;
        var preview = !view.Active && radar && RadarPreviewRequested;
        if ((!view.Active && !preview) || !cfg.PvpTacticalHud) return;

        var reach = radar ? RadarDisplayRange(combat, preview) : 0;
        if (preview) view = RadarSample(reach);
        var watch = cfg.PvpEnemyWatch;
        var warning = !preview && cfg.PvpPredictGuard && view.Danger;
        var retreat = cfg.PvpRetreat && view.Retreat;
        if (!(radar || watch || warning || retreat)) return;

        var viewport = ImGui.GetMainViewport();
        var em = ImGui.GetFontSize();
        var editing = RadarOptionsVisible;
        var size = editing ? radarSizeDraft ?? cfg.PvpRadarSize : cfg.PvpRadarSize;
        if (!PvpRadarLayout.Create(viewport.WorkPos, viewport.WorkSize, em, size, radar, watch,
            cfg.PvpPredictGuard, cfg.PvpRetreat, out var layout, cfg.PvpRadarStyle)) return;
        var width = layout.Width;
        var line = layout.Line;
        var radius = layout.Radius;
        var height = layout.Height(warning, retreat);
        var movable = radar && !cfg.PvpRadarLocked;
        var percent = new Vector2(cfg.PvpRadarX, cfg.PvpRadarY);
        if (editing && movable) percent = new(radarXDraft ?? percent.X, radarYDraft ?? percent.Y);
        var origin = movable ? DragRadar(combat.Preferences, layout, percent, height) :
            layout.Origin(percent.X, percent.Y);
        if (!RadarIntersectsViewport(origin, new(width, height))) return;
        var draw = ImGui.GetForegroundDrawList(viewport);
        const uint white = 0xFFF6F4EF, muted = 0xFFD4C9BE, amber = 0xFF68CEFF, mint = 0xFFABD976;
        const uint panel = 0xB01B1310;
        var compact = layout.Style == RadarStyle.Compact;
        var columnX = origin.X;
        var columnWidth = 2 * layout.Center.X;
        if (compact)
        {
            draw.AddRectFilled(origin, origin + new Vector2(width, line + .45f * em), panel, .5f * em);
            if (watch || warning || retreat)
                draw.AddRectFilled(origin + new Vector2(0, layout.InfoY - .26f * em),
                    origin + new Vector2(width, height), panel, .5f * em);
        }
        else if (layout.Style == RadarStyle.Side)
        {
            draw.AddRectFilled(origin, origin + new Vector2(columnWidth, height), panel, .5f * em);
            var rows = (watch ? 2 : 0) + (warning ? 1 : 0) + (retreat ? 1 : 0);
            if (rows > 0)
                draw.AddRectFilled(origin + new Vector2(layout.InfoX, layout.InfoY - .45f * em),
                    origin + new Vector2(width, layout.InfoY + rows * line + .5f * em), panel, .5f * em);
        }
        else draw.AddRectFilled(origin, origin + new Vector2(width, height), panel, .5f * em);
        if (movable) draw.AddRect(origin, origin + new Vector2(width, height), mint, .5f * em);
        var y = origin.Y + .45f * em;
        void Label(float fraction, string text, uint color)
        {
            var x = columnX + columnWidth * fraction - ImGui.CalcTextSize(text).X * .5f;
            draw.AddText(new Vector2(x, y), color, text);
        }

        static Vector2 RightAngle(Vector2 v) => new(-v.Y, v.X);
        var retreatDirection = Vector2.Zero;
        if (radar)
        {
            var camera = Vector2.Zero;
            if (cfg.PvpRadarFollowCamera) combat.TryRadarCamera(out camera);
            var angle = editing ? radarAngleDraft ?? cfg.PvpRadarAngle : cfg.PvpRadarAngle;
            var axes = RadarAxes.From(angle, camera);
            if (retreat && float.IsFinite(view.SafeAngle)) retreatDirection = axes.Heading(view.SafeAngle);
            var colors = editing && radarColorDraft != null ? radarColorDraft : cfg.PvpRadarColors;
            var counts = view.RadarCounts(reach);
            Label(.18f, preview ? "预览" : $"敌 {counts.Enemies}", colors.Enemy);
            Label(.5f, $"{reach}m", white);
            Label(.82f, preview ? $"{PvpAwareness.Radius}m" : $"友 {counts.Allies}", colors.Ally);
            y += line;
            var center = origin + layout.Center;
            var scale = radius / PvpAwareness.Radius;
            draw.AddCircleFilled(center, radius, compact ? 0xBA0D0805u : 0x720D0805u);
            var rings = colors.Rings(view, reach);
            var stroke = MathF.Max(1.5f, em * .095f);
            draw.AddCircle(center, radius, rings.Outer, 0, stroke);
            var ringRadius = reach * scale;
            draw.AddLine(center - Vector2.UnitY * radius, center + Vector2.UnitY * radius, 0x40867767);
            draw.AddLine(center - Vector2.UnitX * radius, center + Vector2.UnitX * radius, 0x40867767);
            var markerSize = MathF.Min(.32f * radius, .7f * em + .095f * radius);
            var northDirection = axes.Screen(-Vector2.UnitY);
            var nearNorth = Vector2.Dot(northDirection, retreatDirection) > .78f;
            var northInset = nearNorth ? 1.32f * markerSize + .5f * em : .5f * em;
            var north = center + northDirection * MathF.Max(.72f * em, radius - northInset);
            draw.AddText(north - ImGui.CalcTextSize("北") * .5f, muted, "北");
            if (!preview && layout.Style == RadarStyle.Classic) Label(.85f, $"{PvpAwareness.Radius}m", muted);

            // When the user sets 100 m, leave the outer stroke visible around the inner one.
            var inner = MathF.Min(ringRadius, radius - stroke * 1.4f);
            draw.AddCircle(center, MathF.Max(1, inner), rings.Inner, 0, stroke);
            // Crowds often overlap. Paint ordinary contacts first, then in-range enemies and threats.
            for (var layer = 0; layer < 3; ++layer)
            foreach (ref readonly var c in view.Contacts)
            {
                var (color, threat) = colors.Marker(c, reach);
                if (layer != (threat ? 2 : c.Enemy && c.DistanceSquared <= reach * reach ? 1 : 0)) continue;
                var p = center + axes.Screen(new(c.X, c.Z)) * scale;
                var dot = (threat ? .21f : .15f) * em;
                draw.AddCircleFilled(p, dot + 1, threat ? 0xFFECE8FFu : 0xBEA59990u, 12);
                draw.AddCircleFilled(p, dot, color, 12);
            }
            if (float.IsFinite(view.Heading))
            {
                var d = axes.Heading(view.Heading);
                var arrow = Math.Clamp(ringRadius * 1.4f, em * .52f, em);
                var side = RightAngle(d) * (.24f * arrow);
                var tail = center - d * (.23f * arrow);
                draw.AddCircleFilled(center, .42f * arrow, 0xD4171009);
                draw.AddTriangleFilled(center + d * (.58f * arrow), tail + side, tail - side, white);
            }
            if (inner < .55f * em)
                draw.AddCircle(center, MathF.Max(1, inner), rings.Inner, 0, stroke);
            if (retreatDirection != Vector2.Zero)
                DrawRetreatDirection(draw, center, radius, markerSize, retreatDirection);
        }

        columnX = origin.X + layout.InfoX;
        columnWidth = layout.InfoWidth;
        y = origin.Y + layout.InfoY;
        if (watch)
        {
            // Each column is the most recent observed use among visible enemies, never a cooldown estimate.
            float guard = -1, purify = -1, limit = -1;
            static float Latest(float best, float age) => age >= 0 && (best < 0 || age < best) ? age : best;
            static string Age(float seconds) => seconds < 0 ? "—" : $"{(int)seconds}秒前";
            foreach (ref readonly var c in view.Contacts)
            {
                if (!c.Enemy) continue;
                guard = Latest(guard, c.GuardAgo);
                purify = Latest(purify, c.PurifyAgo);
                limit = Latest(limit, c.LimitAgo);
            }
            if (compact)
            {
                static string ShortAge(float seconds) => seconds < 0 ? "—" : $"{(int)seconds}s";
                Label(.17f, $"防 {ShortAge(guard)}", white);
                Label(.5f, $"净 {ShortAge(purify)}", white);
                Label(.83f, $"极 {ShortAge(limit)}", white);
            }
            else
            {
                Label(.18f, "敌防御", muted);
                Label(.5f, "敌净化", muted);
                Label(.82f, "敌极限技", muted);
                y += line;
                Label(.18f, Age(guard), white);
                Label(.5f, Age(purify), white);
                Label(.82f, Age(limit), white);
            }
            y += line;
        }
        if (warning)
        {
            Label(.5f, $"{(view.ShouldGuard ? "防御" : "警戒")}  锁定 {view.Targeting}  来袭 {view.Attackers}", amber);
            y += line;
        }
        if (retreat)
        {
            var hint = "建议撤退  ·  留意退路";
            if (float.IsFinite(view.SafeAngle))
            {
                var sector = (int)MathF.Round(view.SafeAngle * (4 / MathF.PI)) & 7;
                var bearing = sector switch
                {
                    0 => "南", 1 => "东南", 2 => "东", 3 => "东北",
                    4 => "北", 5 => "西北", 6 => "西", _ => "西南"
                };
                hint = $"建议撤退  ·  {bearing}";
            }
            // Reuse the reserved text row so entering and leaving danger never moves the dial.
            var middle = new Vector2(columnX + columnWidth / 2, y + .5f * em);
            var half = new Vector2(columnWidth / 2 - .3f * em, .63f * em);
            draw.AddRectFilled(middle - half, middle + half, RetreatGreen, .24f * em);
            var textWidth = ImGui.CalcTextSize(hint).X;
            var shift = retreatDirection != Vector2.Zero && textWidth + 1.6f * em < 2 * half.X ? .65f * em : 0;
            if (shift > 0)
            {
                var icon = middle - Vector2.UnitX * (textWidth / 2 + shift);
                var back = icon - retreatDirection * (.32f * em);
                var wing = RightAngle(retreatDirection) * (.36f * em);
                draw.AddTriangleFilled(icon + retreatDirection * (.47f * em), back + wing, back - wing, RetreatInk);
            }
            draw.AddText(new Vector2(middle.X - textWidth / 2 + shift, y), RetreatInk, hint);
        }
    }

    private static void DrawRetreatDirection(ImDrawListPtr draw, Vector2 center, float radius, float size, Vector2 d)
    {
        var angle = MathF.Atan2(d.Y, d.X);
        var side = new Vector2(-d.Y, d.X) * (.78f * size);
        var tip = center + d * (radius - .09f * size);
        // Bracket the two chevrons with short arcs just inside the 100 m ring.
        var gap = 1.12f * size / radius;
        var span = gap + .32f;
        void Stroke(uint color, float thickness)
        {
            var r = radius - .28f * size;
            draw.PathArcTo(center, r, angle - span, angle - gap, 10);
            draw.PathStroke(color, ImDrawFlags.None, thickness);
            draw.PathArcTo(center, r, angle + gap, angle + span, 10);
            draw.PathStroke(color, ImDrawFlags.None, thickness);
            for (var i = 0; i < 2; ++i)
            {
                var head = tip - d * (i * .51f * size);
                var back = head - d * (.51f * size);
                draw.PathLineTo(back + side);
                draw.PathLineTo(head);
                draw.PathLineTo(back - side);
                draw.PathStroke(color, ImDrawFlags.None, thickness);
            }
        }
        Stroke(RetreatInk, .40f * size);
        Stroke(RetreatGreen, .22f * size);
    }
}
