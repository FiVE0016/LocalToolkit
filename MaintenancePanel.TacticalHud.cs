using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    internal static void DrawTacticalHud(PvpCombatModule combat)
    {
        var view = combat.Awareness;
        var cfg = combat.Preferences.Current;
        var radar = cfg.PvpRadar;
        var preview = !view.Active && radar && RadarPreviewRequested;
        if ((!view.Active && !preview) || !cfg.PvpTacticalHud) return;

        var contacts = preview ? ReadOnlySpan<PvpAwareness.Contact>.Empty : view.Contacts;
        var watch = cfg.PvpEnemyWatch;
        var warning = !preview && cfg.PvpPredictGuard && view.Danger;
        var retreat = !preview && cfg.PvpRetreat && view.Retreat;
        if (!(radar || watch || warning || retreat)) return;

        var viewport = ImGui.GetMainViewport();
        var em = ImGui.GetFontSize();
        var editing = RadarOptionsVisible;
        var size = editing ? radarSizeDraft ?? cfg.PvpRadarSize : cfg.PvpRadarSize;
        if (!PvpRadarLayout.Create(viewport.WorkPos, viewport.WorkSize, em, size, radar, watch,
            cfg.PvpPredictGuard, cfg.PvpRetreat, out var layout)) return;
        var width = layout.Width;
        var line = layout.Line;
        var radius = layout.Radius;
        var height = layout.BaseHeight + (warning ? line : 0f) + (retreat ? line : 0f);
        var movable = radar && !cfg.PvpRadarLocked;
        var percent = new Vector2(cfg.PvpRadarX, cfg.PvpRadarY);
        if (editing && movable) percent = new(radarXDraft ?? percent.X, radarYDraft ?? percent.Y);
        var origin = movable ? DragRadar(combat.Preferences, layout, percent, height) :
            layout.Origin(percent.X, percent.Y);
        if (!RadarIntersectsViewport(origin, new(width, height))) return;
        var draw = ImGui.GetForegroundDrawList(viewport);
        const uint white = 0xFFF6F4EF, muted = 0xFFD4C9BE, danger = 0xFF7773FF,
            ally = 0xFFF1DA68, amber = 0xFF68CEFF, mint = 0xFFABD976;
        draw.AddRectFilled(origin, origin + new Vector2(width, height), 0xB01B1310, .5f * em);
        if (movable) draw.AddRect(origin, origin + new Vector2(width, height), mint, .5f * em);
        var y = origin.Y + .45f * em;
        void Label(float fraction, string text, uint color)
        {
            var x = origin.X + width * fraction - ImGui.CalcTextSize(text).X * .5f;
            draw.AddText(new Vector2(x, y), color, text);
        }

        static Vector2 RightAngle(Vector2 v) => new(-v.Y, v.X);
        if (radar)
        {
            var camera = Vector2.Zero;
            if (cfg.PvpRadarFollowCamera) combat.TryRadarCamera(out camera);
            var angle = editing ? radarAngleDraft ?? cfg.PvpRadarAngle : cfg.PvpRadarAngle;
            var axes = RadarAxes.From(angle, camera);
            var reach = RadarDisplayRange(combat, preview);
            var counts = view.RadarCounts(reach);
            Label(.18f, preview ? "预览" : $"敌 {counts.Enemies}", danger);
            Label(.5f, $"{reach}m", white);
            Label(.82f, preview ? $"{PvpAwareness.Radius}m" : $"友 {counts.Allies}", ally);
            y += line;
            var center = new Vector2(origin.X + width / 2, y + radius + .1f * em);
            var scale = radius / PvpAwareness.Radius;
            draw.AddCircleFilled(center, radius, 0x720D0805);
            draw.AddCircle(center, radius, 0x859A8C7E);
            var ringRadius = reach * scale;
            draw.AddLine(center - Vector2.UnitY * radius, center + Vector2.UnitY * radius, 0x40867767);
            draw.AddLine(center - Vector2.UnitX * radius, center + Vector2.UnitX * radius, 0x40867767);
            var north = center + axes.Screen(-Vector2.UnitY) * (radius - .5f * em);
            draw.AddText(north - ImGui.CalcTextSize("北") * .5f, muted, "北");
            if (!preview) Label(.85f, $"{PvpAwareness.Radius}m", muted);

            foreach (ref readonly var c in contacts)
            {
                var p = center + axes.Screen(new(c.X, c.Z)) * scale;
                var threat = cfg.PvpPredictGuard && (c.Attacking || c.Targeting);
                draw.AddCircleFilled(p, (threat ? .18f : .13f) * em, threat ? amber : c.Enemy ? danger : ally, 8);
            }
            if (retreat && float.IsFinite(view.SafeAngle))
            {
                var d = axes.Heading(view.SafeAngle);
                var tip = center + d * (radius + .08f * em);
                var side = RightAngle(d) * (.32f * em);
                var tail = tip - d * (.6f * em);
                draw.AddTriangleFilled(tip, tail + side, tail - side, mint);
            }
            if (!preview && float.IsFinite(view.Heading))
            {
                var d = axes.Heading(view.Heading);
                var arrow = Math.Clamp(ringRadius * 1.4f, em * .52f, em);
                var side = RightAngle(d) * (.24f * arrow);
                var tail = center - d * (.23f * arrow);
                draw.AddCircleFilled(center, .42f * arrow, 0xD4171009);
                draw.AddTriangleFilled(center + d * (.58f * arrow), tail + side, tail - side, white);
            }
            // Short melee ranges would be hidden under the player's center dot.
            draw.AddCircle(center, ringRadius, 0xD5CEBEAC);
            y = origin.Y + .45f * em + layout.RadarHeight;
        }

        if (watch)
        {
            // Each column is the most recent observed use among visible enemies, never a cooldown estimate.
            float guard = -1, purify = -1, limit = -1;
            static float Latest(float best, float age) => age >= 0 && (best < 0 || age < best) ? age : best;
            static string Age(float seconds) => seconds < 0 ? "—" : $"{(int)seconds}秒前";
            foreach (ref readonly var c in contacts)
            {
                if (!c.Enemy) continue;
                guard = Latest(guard, c.GuardAgo);
                purify = Latest(purify, c.PurifyAgo);
                limit = Latest(limit, c.LimitAgo);
            }
            Label(.18f, "敌防御", muted);
            Label(.5f, "敌净化", muted);
            Label(.82f, "敌极限技", muted);
            y += line;
            Label(.18f, Age(guard), white);
            Label(.5f, Age(purify), white);
            Label(.82f, Age(limit), white);
            y += line;
        }
        if (warning)
        {
            Label(.5f, $"{(view.ShouldGuard ? "防御" : "警戒")}  锁定 {view.Targeting}  来袭 {view.Attackers}", amber);
            y += line;
        }
        if (retreat)
        {
            var hint = "留意退路";
            if (float.IsFinite(view.SafeAngle))
            {
                var sector = (int)MathF.Round(view.SafeAngle * (4 / MathF.PI)) & 7;
                var bearing = sector switch
                {
                    0 => "南", 1 => "东南", 2 => "东", 3 => "东北",
                    4 => "北", 5 => "西北", 6 => "西", _ => "西南"
                };
                hint = $"建议后撤  ·  偏{bearing}";
            }
            Label(.5f, hint, mint);
        }
    }
}
