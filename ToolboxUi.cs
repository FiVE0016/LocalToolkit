using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static class ToolboxUi
{
    internal static readonly Vector4 Accent = new(.42f, .9f, .79f, 1);
    internal static readonly Vector4 Selected = new(.09f, .31f, .31f, 1);
    internal static readonly Vector4 Rail = new(.062f, .09f, .12f, .98f);
    internal static readonly Vector4 Surface = new(.105f, .14f, .18f, .98f);
    internal static Action<HelpTopic>? Favorite;
    internal static ToolLink? Jump;

    // Scope all overrides to our own Begin/End. Other Dalamud windows keep
    // the player's fonts, scaling and theme, even if a panel fails to draw.
    internal readonly struct Theme : IDisposable
    {
        private readonly int colors;
        public Theme()
        {
            var n = 0;
            void Color(ImGuiCol key, Vector4 color) { ImGui.PushStyleColor(key, color); ++n; }
            Color(ImGuiCol.Text, new(.91f, .94f, .96f, 1));
            Color(ImGuiCol.TextDisabled, new(.64f, .71f, .78f, 1));
            Color(ImGuiCol.WindowBg, new(.078f, .105f, .14f, .96f));
            Color(ImGuiCol.PopupBg, Surface);
            Color(ImGuiCol.TitleBg, Rail);
            Color(ImGuiCol.TitleBgActive, new(.11f, .19f, .23f, 1));
            Color(ImGuiCol.Border, new(.25f, .32f, .4f, .85f));
            Color(ImGuiCol.Separator, new(.23f, .3f, .36f, .84f));
            Color(ImGuiCol.Button, new(.16f, .22f, .28f, 1));
            Color(ImGuiCol.ButtonHovered, new(.15f, .36f, .37f, 1));
            Color(ImGuiCol.ButtonActive, Selected);
            Color(ImGuiCol.FrameBg, new(.145f, .19f, .245f, 1));
            Color(ImGuiCol.FrameBgHovered, new(.19f, .3f, .36f, 1));
            Color(ImGuiCol.FrameBgActive, Selected);
            Color(ImGuiCol.Header, new(.14f, .2f, .26f, 1));
            Color(ImGuiCol.HeaderHovered, new(.17f, .33f, .36f, 1));
            Color(ImGuiCol.HeaderActive, Selected);
            Color(ImGuiCol.CheckMark, Accent);
            Color(ImGuiCol.SliderGrab, Accent);
            Color(ImGuiCol.SliderGrabActive, new(.7f, .97f, .86f, 1));
            Color(ImGuiCol.TableHeaderBg, new(.15f, .21f, .28f, 1));
            Color(ImGuiCol.TableRowBgAlt, new(.3f, .4f, .5f, .10f));
            colors = n;
            var unit = ImGui.GetFontSize();
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, unit * .27f);
            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, unit * .4f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, unit * .5f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(unit * .73f));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(unit * .48f, unit * .29f));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(unit * .42f, unit * .42f));
        }
        public void Dispose()
        {
            ImGui.PopStyleVar(6);
            ImGui.PopStyleColor(colors);
        }
    }

    internal static void Section(string title)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Accent, title);
        ImGui.Separator();
    }

    internal static bool Tab(string title, bool active, float width = 0)
    {
        if (active)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, Selected);
            ImGui.PushStyleColor(ImGuiCol.Text, Accent);
        }
        try { return ImGui.Button(title, new Vector2(width, 0)); }
        finally { if (active) ImGui.PopStyleColor(2); }
    }

    internal static bool Toggle(string label, ref bool value, string? id = null)
    {
        // Retain a native keyboard/gamepad button, with a wrapped clickable
        // label. Its visible width leaves room for the existing inline help.
        var font = ImGui.GetFontSize();
        var size = new Vector2(font * 2.08f, ImGui.GetFrameHeight());
        ImGui.PushID(id ?? label);
        ImGui.BeginGroup();
        try
        {
            var start = ImGui.GetCursorScreenPos();
            var empty = Vector4.Zero;
            ImGui.PushStyleColor(ImGuiCol.Button, empty);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, empty);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, empty);
            bool changed;
            try { changed = ImGui.Button("##toggle", size); }
            finally { ImGui.PopStyleColor(3); }
            var hover = ImGui.IsItemHovered();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.PushTextWrapPos(0);
            try { ImGui.TextUnformatted(label); }
            finally { ImGui.PopTextWrapPos(); }
            changed |= ImGui.IsItemClicked();
            hover |= ImGui.IsItemHovered();
            if (changed) value = !value;
            var draw = ImGui.GetWindowDrawList();
            float r = font * .55f, mid = start.Y + size.Y * .5f;
            var color = value ? new Vector4(.10f,.63f,.53f,1) : new Vector4(.32f,.39f,.47f,1);
            if (hover) color = Vector4.Lerp(color, Vector4.One, .16f);
            draw.AddRectFilled(new(start.X, mid-r), new(start.X+size.X, mid+r), ImGui.GetColorU32(color), r);
            draw.AddCircleFilled(new(start.X+(value ? size.X-r : r), mid), r * .70f, ImGui.GetColorU32(Vector4.One));
            return changed;
        }
        finally { ImGui.EndGroup(); ImGui.PopID(); }
    }

    internal static bool Header(string title, ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.None)
    {
        if (Jump?.Header == title) ImGui.SetNextItemOpen(true, ImGuiCond.Always);
        return ImGui.CollapsingHeader(title, flags);
    }

    internal static void Reveal(HelpTopic topic)
    {
        if (Jump?.Topic != topic) return;
        ImGui.SetScrollHereY(.25f);
        Jump = null;
    }
}
