using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static bool radarPreview;
    private static int radarOptionsFrame = -5;
    private static int? radarSizeDraft;
    private static float? radarXDraft, radarYDraft, radarAngleDraft;
    private static string? radarLayoutError, radarSoundError, radarTestError;
    private static Vector2? radarDrag;
    private static Vector2 radarGrabOffset;
    private static int radarGrabFrame = -5;

    // The overlay is drawn before the settings window. Preview expires when the page closes.
    private static bool RadarOptionsVisible => ImGui.GetFrameCount() - radarOptionsFrame is 0 or 1;
    internal static bool RadarPreviewRequested => radarPreview && RadarOptionsVisible;

    private static void SaveRadar(ToolboxPreferences p, Action<Configuration> change)
    {
        try
        {
            p.Update(change);
            radarLayoutError = null;
        }
        catch (Exception error)
        {
            radarLayoutError = $"雷达设置保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
        }
    }

    private static void DrawRadarOptions(PvpCombatModule combat)
    {
        var p = combat.Preferences;
        var c = p.Current;
        if (!RadarOptionsVisible)
        {
            radarPreview = false;
            radarColorDraft = null;
            radarSizeDraft = null;
            radarXDraft = radarYDraft = radarAngleDraft = null;
            radarTestError = null;
            radarEditJob = 0;
            radarOffsetDraft = radarRangeDraft = null;
            radarConfirmReset = false;
            radarRangeError = null;
        }
        radarOptionsFrame = ImGui.GetFrameCount();
        ToolboxUi.Section("雷达设置");
        var enabled = c.PvpRadar && c.PvpTacticalHud;
        if (!enabled || combat.Awareness is { Active: true }) radarPreview = false;
        if (!enabled) ImGui.TextWrapped("开启「战场雷达」和「显示战术浮层」后生效。");
        else if (combat.Awareness is not { Active: true })
            ToolboxUi.Toggle("局外预览雷达", ref radarPreview);

        var locked = c.PvpRadarLocked;
        if (ToolboxUi.Toggle("锁定雷达位置", ref locked))
            SaveRadar(p, next => next.PvpRadarLocked = locked);
        ToolboxHelp.Inline(ToolboxHelp.PvpRadarLayout);
        if (!locked) ImGui.TextWrapped("可拖出屏幕边缘。拖动位置数值微调，或按住 Ctrl 点击输入，支持负数和超过 100%。");

        var width = MathF.Max(ImGui.GetFontSize() * 3, MathF.Min(ImGui.GetFontSize() * 13,
            ImGui.GetContentRegionAvail().X - ImGui.GetFontSize() * 5));
        DrawRadarStyle(p, width);
        DrawRadarColors(p);
        var size = Math.Clamp(radarSizeDraft ?? c.PvpRadarSize, 50, 250);
        ImGui.SetNextItemWidth(width);
        ImGui.SliderInt("雷达大小", ref size, 50, 250, "%d%%", ImGuiSliderFlags.AlwaysClamp);
        radarSizeDraft = ImGui.IsItemActive() ? size : null;
        if (ImGui.IsItemDeactivatedAfterEdit() && size != c.PvpRadarSize)
            SaveRadar(p, next => next.PvpRadarSize = size);

        void Adjust(string label, float current, float? max, string format, ref float? draft,
            Action<Configuration, float> write)
        {
            var value = draft ?? current;
            ImGui.SetNextItemWidth(width);
            if (max is { } limit)
            {
                value = Math.Clamp(value, 0, limit);
                ImGui.SliderFloat(label, ref value, 0, limit, format, ImGuiSliderFlags.AlwaysClamp);
            }
            else
            {
                // Equal bounds make DragFloat unbounded, including direct keyboard input.
                ImGui.DragFloat(label, ref value, .1f, 0, 0, format);
            }
            draft = ImGui.IsItemActive() ? value : null;
            if (ImGui.IsItemDeactivatedAfterEdit() && float.IsFinite(value) && value != current)
                SaveRadar(p, next => write(next, value));
        }

        if (!locked)
        {
            Adjust("水平位置", c.PvpRadarX, null, "%.1f%%", ref radarXDraft, static (n, v) => n.PvpRadarX = v);
            Adjust("垂直位置", c.PvpRadarY, null, "%.1f%%", ref radarYDraft, static (n, v) => n.PvpRadarY = v);
        }
        else radarXDraft = radarYDraft = null;

        var follow = c.PvpRadarFollowCamera;
        if (ToolboxUi.Toggle("跟随镜头朝向", ref follow))
            SaveRadar(p, next => next.PvpRadarFollowCamera = follow);
        if (!follow)
        {
            Adjust("固定朝向", c.PvpRadarAngle, 360, "%.1f°", ref radarAngleDraft, static (n, v) => n.PvpRadarAngle = v);
            ImGui.TextWrapped("雷达上方指向  0° 北 · 90° 东 · 180° 南 · 270° 西");
        }
        else radarAngleDraft = null;
        if (ImGui.Button("雷达移回屏幕中央"))
            SaveRadar(p, static n => { n.PvpRadarX = 50; n.PvpRadarY = 50; });
        ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize("恢复默认雷达布局").X + 2 * ImGui.GetStyle().FramePadding.X);
        if (ImGui.Button("恢复默认雷达布局"))
        {
            SaveRadar(p, static n =>
            {
                n.PvpRadarStyle = RadarStyle.Classic;
                n.PvpRadarSize = 100;
                n.PvpRadarLocked = true;
                n.PvpRadarX = 100;
                n.PvpRadarY = 45;
                n.PvpRadarAngle = 0;
                n.PvpRadarFollowCamera = false;
            });
        }
        if (radarLayoutError != null) ImGui.TextWrapped(radarLayoutError);
        DrawRadarRange(combat, width);
        DrawCombatOption(p, null, ToolboxHelp.PvpRadarSound, ToolboxHelp.PvpRadarSound.Title,
            static n => n.PvpRadarSound, static (n, v) => n.PvpRadarSound = v, ref radarSoundError);
        DrawRadarSoundPicker(combat);
    }

    private static bool RadarIntersectsViewport(Vector2 origin, Vector2 size)
    {
        var viewport = ImGui.GetMainViewport();
        var local = origin - viewport.Pos;
        return local.X < viewport.Size.X && local.Y < viewport.Size.Y && local.X + size.X > 0 && local.Y + size.Y > 0;
    }

    private static Vector2 DragRadar(ToolboxPreferences p, PvpRadarLayout layout, Vector2 percent, float height)
    {
        var frame = ImGui.GetFrameCount();
        if (frame - radarGrabFrame != 1) radarDrag = null;
        var pos = radarDrag ?? percent;
        var origin = layout.Origin(pos.X, pos.Y);
        var size = new Vector2(layout.Width, height);
        // A saved offscreen radar must not leave an invisible input window behind.
        if (!radarDrag.HasValue && !RadarIntersectsViewport(origin, size)) return origin;
        ImGui.SetNextWindowViewport(ImGui.GetMainViewport().ID);
        ImGui.SetNextWindowPos(origin, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        var visible = ImGui.Begin("###LocalToolkit.Pvp.RadarDrag", flags);
        try
        {
            if (visible) ImGui.InvisibleButton("##RadarDragArea", size);
            // Keep the current grab until release even when the entire map is clipped.
            var active = visible ? ImGui.IsItemActive() : radarDrag.HasValue && ImGui.IsMouseDown(ImGuiMouseButton.Left);
            if (active || (visible && ImGui.IsItemHovered())) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            if (active)
            {
                var mouse = ImGui.GetMousePos();
                if (!float.IsFinite(mouse.LengthSquared())) return origin;
                if (!radarDrag.HasValue) radarGrabOffset = mouse - origin;
                if (ImGui.IsMouseDragging(ImGuiMouseButton.Left))
                    pos = layout.Percentages(mouse - radarGrabOffset, percent);
                radarDrag = pos;
                radarGrabFrame = frame;
                return layout.Origin(pos.X, pos.Y);
            }
            if (radarDrag.HasValue)
            {
                radarDrag = null;
                if (ImGui.IsMouseReleased(ImGuiMouseButton.Left) && pos != percent)
                    SaveRadar(p, next => { next.PvpRadarX = pos.X; next.PvpRadarY = pos.Y; });
            }
            return origin;
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(3);
        }
    }
}
