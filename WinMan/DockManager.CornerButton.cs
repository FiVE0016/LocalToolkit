using System.Numerics;
using Dalamud.Bindings.ImGui;
using LocalToolkit.WinMan.Core;

namespace LocalToolkit.WinMan;

internal sealed unsafe partial class DockManager
{
    private readonly Dictionary<ScreenRect, int> cornerSlots = [];

    private static float CornerButtonSize() => Math.Clamp(MathF.Ceiling(ImGui.GetFrameHeight() + 4), 28, 40);

    private void CollapseToCorner(ManagedGroup group)
    {
        // The normal host is not submitted at all. Its viewport must not cover the
        // desktop while only an expand triangle is visible.
        var changed = !group.Collapsed || group.Dirty;
        group.CornerButtonVisible = true;
        group.Collapsed = true;
        group.PendingCollapse = null;
        group.WasMoving = false;
        group.Dirty = false;
        if (tabDragGroupId == group.Id) tabDrag.Reset();
        if (changed) save();
    }

    private void DrawCornerButton(ManagedGroup group, bool collapsed)
    {
        // Even a borderless group needs a reachable button when the taskbar is visible.
        var viewport = ImGui.GetMainViewport();
        var area = (ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0
            ? MonitorLayout.WindowArea(group.Bounds, false)
            : new ScreenRect(viewport.WorkPos.X, viewport.WorkPos.Y, viewport.WorkSize.X, viewport.WorkSize.Y);
        if (area.Width <= 0 || area.Height <= 0) return;
        var slot = cornerSlots.GetValueOrDefault(area);
        cornerSlots[area] = slot + 1;
        var size = CornerButtonSize();
        var corner = config.ExpandCorner;
        var pos = CornerPosition(area, corner, size, slot);
        var shape = CornerTriangle.Create(pos, size, corner);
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
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNavFocus;
        var mouse = ImGui.GetMousePos();
        if (mouse.X >= pos.X && mouse.X < pos.X + size && mouse.Y >= pos.Y && mouse.Y < pos.Y + size &&
            !shape.Contains(mouse))
            flags |= ImGuiWindowFlags.NoMouseInputs;
        var visible = ImGui.Begin($"###LocalToolkit.WinMan.Expand.{group.Id}", flags);
        try
        {
            if (!visible) return;
            var window = ImGuiP.GetCurrentWindow();
            UpdateHostTopMost(window);
            // The restored host and its active tab must never take the next click here.
            ImGuiP.BringWindowToDisplayFront(window);
            shape = CornerTriangle.Create(ImGui.GetWindowPos(), size, corner);
            ClipCornerViewport(window, corner, size);
            var clicked = ImGui.InvisibleButton("##Expand", new Vector2(size)) &&
                shape.Contains(mouse) && shape.Contains(ImGui.GetIO().MouseClickedPos[0]);
            var hovered = shape.Contains(mouse) && ImGui.IsItemHovered();
            var pressed = hovered && ImGui.IsItemActive();
            var show = !config.CornerButtonHoverOnly || hovered;
            var alpha = pressed ? 196u : hovered ? 156u : 112u;
            SetCornerOpacity(window, show, alpha);
            if (show)
                ImGui.GetWindowDrawList().AddTriangleFilled(shape.Origin, shape.A, shape.B, alpha << 24);
            if (hovered && config.Groups.Count > 1)
                ImGui.SetTooltip($"{group.Title} · {(collapsed ? "展开" : "收起")}");
            if (clicked)
            {
                group.PendingCollapse = !collapsed;
                if (collapsed)
                {
                    group.Collapsed = false;
                    save();
                }
            }
        }
        finally
        {
            ImGui.End();
            ImGui.PopStyleVar(4);
        }
    }

    private readonly record struct CornerTriangle(Vector2 Origin, Vector2 A, Vector2 B)
    {
        internal static CornerTriangle Create(Vector2 pos, float size, ExpandButtonCorner corner)
        {
            var left = corner is ExpandButtonCorner.TopLeft or ExpandButtonCorner.BottomLeft;
            var top = corner is ExpandButtonCorner.TopLeft or ExpandButtonCorner.TopRight;
            var origin = pos + new Vector2(left ? 0 : size, top ? 0 : size);
            var x = origin + new Vector2(left ? size : -size, 0);
            var y = origin + new Vector2(0, top ? size : -size);
            // ImGui filled paths use clockwise winding, including mirrored corners.
            return left == top ? new(origin, x, y) : new(origin, y, x);
        }

        internal bool Contains(Vector2 mouse)
        {
            var min = Vector2.Min(A, B);
            var max = Vector2.Max(A, B);
            if (mouse.X < min.X || mouse.Y < min.Y || mouse.X >= max.X || mouse.Y >= max.Y)
                return false;
            var distance = Vector2.Abs(new Vector2(MathF.Floor(mouse.X), MathF.Floor(mouse.Y)) + new Vector2(0.5f) - Origin);
            return distance.X + distance.Y <= max.X - min.X;
        }
    }

    internal static Vector2 CornerPosition(ScreenRect area, ExpandButtonCorner corner, float size, int slot)
    {
        const float spacing = 6f;
        var step = size + spacing;
        var columns = Math.Max(1, (int)((area.Width + spacing) / step));
        var x = slot % columns * step;
        var y = slot / columns * step;
        var left = corner is ExpandButtonCorner.TopLeft or ExpandButtonCorner.BottomLeft;
        var bottom = corner is ExpandButtonCorner.BottomLeft or ExpandButtonCorner.BottomRight;
        var maxX = Math.Max(area.X, area.Right - size);
        var maxY = Math.Max(area.Y, area.Bottom - size);
        return new Vector2(Math.Clamp(left ? area.X + x : maxX - x, area.X, maxX),
            Math.Clamp(bottom ? maxY - y : area.Y + y, area.Y, maxY));
    }
}
