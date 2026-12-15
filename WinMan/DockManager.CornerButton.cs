using System.Numerics;
using Dalamud.Bindings.ImGui;
using LocalToolkit.WinMan.Core;

namespace LocalToolkit.WinMan;

internal sealed unsafe partial class DockManager
{
    private readonly Dictionary<ScreenRect, int> cornerSlots = [];

    private void DrawCornerButton(ManagedGroup group)
    {
        // The normal host is not submitted at all. Its viewport must not cover the
        // desktop or receive clicks outside this square, even with separate viewports.
        var changed = !group.Collapsed || group.Dirty;
        group.CornerButtonVisible = true;
        group.Collapsed = true;
        group.PendingCollapse = null;
        group.WasMoving = false;
        group.Dirty = false;
        if (tabDragGroupId == group.Id) tabDrag.Reset();
        if (changed) save();

        // Even a borderless group needs a reachable button when the taskbar is visible.
        var viewport = ImGui.GetMainViewport();
        var area = (ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0
            ? MonitorLayout.WindowArea(group.Bounds, false)
            : new ScreenRect(viewport.WorkPos.X, viewport.WorkPos.Y, viewport.WorkSize.X, viewport.WorkSize.Y);
        if (area.Width <= 0 || area.Height <= 0) return;
        var slot = cornerSlots.GetValueOrDefault(area);
        cornerSlots[area] = slot + 1;
        var size = Math.Clamp(MathF.Ceiling(ImGui.GetFrameHeight() + 6), 28, 48);
        var pos = CornerPosition(area, config.ExpandCorner, size, slot);
        var windowClass = new ImGuiWindowClass
        {
            ViewportFlagsOverrideSet = ImGuiViewportFlags.NoDecoration | ImGuiViewportFlags.NoTaskBarIcon |
                ImGuiViewportFlags.NoFocusOnAppearing,
        };
        ImGui.SetNextWindowClass(ref windowClass);
        PreferGameViewport(pos, new Vector2(size));
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(size), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNavFocus;
        var visible = ImGui.Begin($"###LocalToolkit.WinMan.Expand.{group.Id}", flags);
        try
        {
            if (!visible) return;
            UpdateHostTopMost(ImGuiP.GetCurrentWindow());
            var clicked = ImGui.InvisibleButton("##Expand", new Vector2(size));
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var start = ImGui.GetItemRectMin();
            var end = ImGui.GetItemRectMax();
            draw.AddRectFilled(start, end, ImGui.IsItemActive() ? 0xFF564330u : hovered ? 0xFF866138u : 0xFF453327u);
            // Four outward corners keep the button independent of font and language.
            var center = (start + end) * 0.5f;
            var radius = MathF.Round(size * 0.24f);
            var arm = MathF.Round(radius * 0.75f);
            var stroke = MathF.Max(2, MathF.Round(size * 0.07f));
            for (var x = -1; x <= 1; x += 2)
                for (var y = -1; y <= 1; y += 2)
                {
                    var p = center + new Vector2(x, y) * radius;
                    draw.AddLine(p, p - new Vector2(x * arm, 0), 0xFFFFFFFF, stroke);
                    draw.AddLine(p, p - new Vector2(0, y * arm), 0xFFFFFFFF, stroke);
                }
            if (hovered && config.Groups.Count > 1) ImGui.SetTooltip(group.Title);
            if (clicked)
            {
                group.PendingCollapse = false;
                group.Collapsed = false;
                save();
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(4);
        }
    }

    internal static Vector2 CornerPosition(ScreenRect area, ExpandButtonCorner corner, float size, int slot)
    {
        const float margin = 6f;
        var step = size + margin;
        var columns = Math.Max(1, (int)((area.Width - margin) / step));
        var x = margin + slot % columns * step;
        var y = margin + slot / columns * step;
        var left = corner is ExpandButtonCorner.TopLeft or ExpandButtonCorner.BottomLeft;
        var bottom = corner is ExpandButtonCorner.BottomLeft or ExpandButtonCorner.BottomRight;
        var maxX = Math.Max(area.X, area.Right - size);
        var maxY = Math.Max(area.Y, area.Bottom - size);
        return new Vector2(Math.Clamp(left ? area.X + x : maxX - x, area.X, maxX),
            Math.Clamp(bottom ? maxY - y : area.Y + y, area.Y, maxY));
    }
}
