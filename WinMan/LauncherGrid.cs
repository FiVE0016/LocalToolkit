using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;

namespace LocalToolkit.WinMan;

internal static class LauncherGrid
{
    private static readonly Vector4 Settings = new(.54f, .76f, 1, 1);

    // Keep each half a separate ImGui item. Pressing one side and releasing over
    // the other must not dispatch either command. The caption is not a button.
    internal static int DrawTile(string name, string fallback, bool loaded, bool main, bool settings,
        bool names, float width, float side, IDalamudTextureWrap? icon)
    {
        var start = ImGui.GetCursorScreenPos();
        var pos = start + new Vector2(MathF.Floor((width - side) * .5f), 0);
        var end = pos + new Vector2(side);
        var mid = MathF.Floor(side * .5f);
        var em = ImGui.GetFontSize();
        var round = side * .16f;
        var draw = ImGui.GetWindowDrawList();
        var enabled = loaded && (main || settings);
        var left = loaded && main;
        var right = loaded && settings;
        ImGui.SetCursorScreenPos(pos);
        var open = ImGui.InvisibleButton("##open", new(mid, side)) && left;
        var overLeft = ImGui.IsItemHovered();
        ImGui.SameLine(0, 0);
        var configure = ImGui.InvisibleButton("##config", new(side - mid, side)) && right;
        var overRight = ImGui.IsItemHovered();
        var accent = overLeft ? ToolboxUi.Accent : Settings;
        var active = overLeft && left || overRight && right;
        var outline = ImGui.GetColorU32(active ? accent : new Vector4(.55f, .72f, .83f, .32f));

        draw.AddRectFilled(pos, end, 0xFF463426, round);
        var hasIcon = false;
        if (icon != null)
        {
            try
            {
                draw.AddImageRounded(icon.Handle, pos, end, Vector2.Zero, Vector2.One, 0xFFFFFFFF, round);
                hasIcon = true;
            }
            catch (ObjectDisposedException) { /* The installer may have just replaced its texture. */ }
        }
        if (!hasIcon)
        {
            var extent = ImGui.CalcTextSize(fallback);
            draw.AddText((pos + end - extent) * .5f, ImGui.GetColorU32(ToolboxUi.Accent), fallback);
        }

        var x = pos.X + mid;
        if (!left) draw.AddRectFilled(pos, new(x, end.Y), 0xAD191410, round, ImDrawFlags.RoundCornersLeft);
        if (!right) draw.AddRectFilled(new(x, pos.Y), end, 0xAD191410, round, ImDrawFlags.RoundCornersRight);
        if (active)
        {
            var tint = ImGui.GetColorU32(accent with { W = ImGui.IsMouseDown(ImGuiMouseButton.Left) ? .42f : .26f });
            var a = overLeft ? pos : new Vector2(x, pos.Y);
            var b = overLeft ? new Vector2(x, end.Y) : end;
            draw.AddRectFilled(a, b, tint, round, overLeft ? ImDrawFlags.RoundCornersLeft : ImDrawFlags.RoundCornersRight);
            draw.AddLine(new(a.X + round, end.Y - 2), new(b.X - round, end.Y - 2), outline, 2);
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }
        if (overLeft || overRight)
        {
            draw.AddLine(new(x, pos.Y), new(x, end.Y), 0x99000000, 2);
            draw.AddLine(new(x, pos.Y), new(x, end.Y), 0x99FFFFFF);
        }
        else if (enabled) draw.AddLine(new(x, pos.Y), new(x, end.Y), 0x36FFFFFF);
        draw.AddRect(pos, end, outline, round, ImDrawFlags.None, active ? 1.6f : 1);
        if ((overLeft || overRight) && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            var hint = !loaded ? "插件未加载" : overLeft ? left ? "打开主界面" : "未提供主界面"
                : right ? "打开设置" : "未提供设置";
            ImGui.BeginTooltip();
            try
            {
                ImGui.TextUnformatted(name);
                ImGui.TextColored(active ? accent : new(.68f, .7f, .74f, 1), hint);
            }
            finally { ImGui.EndTooltip(); }
        }

        ImGui.SetCursorScreenPos(new(start.X, end.Y + .23f * em));
        if (names)
        {
            var caption = Fit(name, width);
            var size = ImGui.CalcTextSize(caption);
            var color = enabled ? ImGui.GetColorU32(ImGuiCol.Text) : ImGui.GetColorU32(ImGuiCol.TextDisabled);
            draw.AddText(new(start.X + MathF.Max(0, (width - size.X) / 2), ImGui.GetCursorScreenPos().Y), color, caption);
        }
        ImGui.Dummy(new(width, (names ? 1.34f : .28f) * em));
        return open ? 1 : configure ? 2 : 0;
    }

    private static string Fit(string name, float width)
    {
        if (ImGui.CalcTextSize(name).X <= width) return name;
        var ends = StringInfo.ParseCombiningCharacters(name);
        var lo = 0;
        var hi = ends.Length;
        while (lo + 1 < hi)
        {
            var mid = (lo + hi) / 2;
            if (ImGui.CalcTextSize(name[..ends[mid]] + "…").X <= width) lo = mid;
            else hi = mid;
        }
        return ends.Length > 0 ? name[..ends[lo]] + "…" : "";
    }
}
