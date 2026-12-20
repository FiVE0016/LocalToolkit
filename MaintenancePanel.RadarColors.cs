using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static readonly string[] radarStyleNames = ["经典上下", "左图右文", "精简圆盘"];
    private static readonly string[] radarSceneNames = ["仅友方", "敌人在射程外", "敌人进入射程", "撤退提示"];
    private static int radarScene = 2;
    private static PvpRadarColors? radarColorDraft;
    private static readonly PvpAwareness radarSample = new();

    // This snapshot is only for the settings preview. Never enqueue effects, alerts or combat inputs.
    private static PvpAwareness RadarSample(int reach)
    {
        var sample = radarSample;
        sample.Begin(10000, MathF.PI);
        sample.Add(1, 21, -38, 39, 100, false, false, false, false, PvpRadarTeam.Flames);
        sample.Add(2, 24, -58, 24, 100, false, false, false, false, PvpRadarTeam.Flames);
        if (radarScene > 0 && reach < PvpAwareness.Radius)
        {
            var distance = (reach + PvpAwareness.Radius) * .5f;
            sample.Add(3, 31, -distance * .6f, -distance * .8f, 100, true, false, false, false, PvpRadarTeam.Maelstrom);
            sample.Add(4, 19, distance, 0, 100, true, false, false, false, PvpRadarTeam.Adder);
        }
        if (radarScene == 2)
        {
            sample.Add(5, 21, -.7f * reach, -.25f * reach, 100, true, false, false, false, PvpRadarTeam.Maelstrom);
            sample.Add(6, 31, .55f * reach, -.6f * reach, 100, true, true, false, false, PvpRadarTeam.Adder);
        }
        if (radarScene == 3)
        {
            sample.Add(7, 21, 11, -8, 100, true, true, false, false, PvpRadarTeam.Maelstrom);
            sample.Add(8, 31, 5, -14, 100, true, true, false, false, PvpRadarTeam.Adder);
        }
        sample.Complete(radarScene == 3 ? 30 : 100);
        return sample;
    }

    private static void DrawRadarStyle(ToolboxPreferences p, float width)
    {
        static int Choice(string label, string[] options, int current, float width)
        {
            ImGui.SetNextItemWidth(width);
            if (!ImGui.BeginCombo(label, options[current])) return current;
            try
            {
                for (var i = 0; i < options.Length; ++i)
                    if (ImGui.Selectable(options[i], current == i)) return i;
            }
            finally { ImGui.EndCombo(); }
            return current;
        }

        var style = (RadarStyle)Choice("雷达布局", radarStyleNames, (int)p.Current.PvpRadarStyle, width);
        if (style != p.Current.PvpRadarStyle) SaveRadar(p, c => c.PvpRadarStyle = style);
        if (radarPreview)
        {
            radarScene = Choice("预览场景", radarSceneNames, radarScene, width);
            if (radarScene == 3 && !p.Current.PvpRetreat)
                ImGui.TextWrapped("开启「撤退提示与突进保护」后可预览撤退方向。");
        }
    }

    private static void DrawRadarColors(ToolboxPreferences p)
    {
        var expanded = ImGui.TreeNode("雷达配色");
        ToolboxHelp.Inline(ToolboxHelp.PvpRadarColors);
        if (!expanded) { radarColorDraft = null; return; }
        try
        {
            var saved = p.Current.PvpRadarColors;
            var next = radarColorDraft ?? saved;
            ImGui.TextWrapped("点击色块修改。射程内优先显示威胁色，其次是普通敌人色。");
            var columns = ImGui.GetContentRegionAvail().X >= 21 * ImGui.GetFontSize() ? 2 : 1;
            if (ImGui.BeginTable("##radarColors", columns))
            {
                static bool Edit(string name, uint color, out uint selected)
                {
                    ImGui.TableNextColumn();
                    var v = ImGui.ColorConvertU32ToFloat4(color);
                    var rgb = new Vector3(v.X, v.Y, v.Z);
                    var edited = ImGui.ColorEdit3(name, ref rgb, ImGuiColorEditFlags.NoInputs);
                    selected = edited ? ImGui.ColorConvertFloat4ToU32(new(rgb, 1)) : color;
                    return edited;
                }

                try
                {
                    if (Edit("恒辉队", next.Flames, out var v)) next = next with { Flames = v };
                    if (Edit("黑涡团", next.Maelstrom, out v)) next = next with { Maelstrom = v };
                    if (Edit("双蛇党", next.Adder, out v)) next = next with { Adder = v };
                    if (columns == 2) ImGui.TableNextColumn();
                    if (Edit("射程内敌人", next.InRange, out v)) next = next with { InRange = v };
                    if (Edit("锁定或命中我", next.Threat, out v)) next = next with { Threat = v };
                    if (Edit("射程圈 · 无敌人", next.InnerClear, out v)) next = next with { InnerClear = v };
                    if (Edit("射程圈 · 有敌人", next.InnerAlert, out v)) next = next with { InnerAlert = v };
                    if (Edit("百米圈 · 无敌人", next.OuterClear, out v)) next = next with { OuterClear = v };
                    if (Edit("百米圈 · 有敌人", next.OuterAlert, out v)) next = next with { OuterAlert = v };
                    if (Edit("其他敌方", next.Enemy, out v)) next = next with { Enemy = v };
                    if (Edit("其他友方", next.Ally, out v)) next = next with { Ally = v };
                }
                finally { ImGui.EndTable(); }
            }
            if (ImGui.SmallButton("恢复默认配色")) next = new();
            // Preview continuously but write the config only when the drag ends.
            radarColorDraft = null;
            if (next == saved) return;
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left)) radarColorDraft = next;
            else SaveRadar(p, c => c.PvpRadarColors = next);
        }
        finally { ImGui.TreePop(); }
    }
}
