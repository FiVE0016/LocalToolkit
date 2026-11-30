using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal sealed record HelpTopic(
    string Title,
    string Purpose,
    string[] Steps,
    string? Scope = null,
    string[]? Commands = null);

internal static class ToolboxHelp
{
    private static readonly (string Title, HelpTopic[] Topics)[] Sections =
    [
        ("多屏窗口管理",
        [
            WindowHelpTopics.Grouping,
            WindowHelpTopics.CandidateControls,
            WindowHelpTopics.GroupControls,
            WindowHelpTopics.Ordering,
            WindowHelpTopics.ToggleAll,
        ]),
        ("窗口行为与诊断",
        [
            WindowHelpTopics.ShiftDock,
            WindowHelpTopics.SeparateViewports,
            WindowHelpTopics.ResizeEdges,
            WindowHelpTopics.MonitorSync,
            WindowHelpTopics.ResizeGroup,
            WindowHelpTopics.SnapEdges,
            WindowHelpTopics.ResizeFeedback,
            WindowHelpTopics.FrameStats,
            WindowHelpTopics.MonitorRefresh,
            WindowHelpTopics.ResizeTrace,
        ]),
        ("插件仓库",
        [
            MaintenanceHelpTopics.RepoRetry,
            MaintenanceHelpTopics.RepoAuto,
        ]),
        ("插件图标",
        [
            MaintenanceHelpTopics.IconsFill,
            MaintenanceHelpTopics.IconsAuto,
            MaintenanceHelpTopics.IconsReload,
        ]),
        ("分队号令栏", [MaintenanceHelpTopics.Squadron]),
        ("身位诊断", [MaintenanceHelpTopics.Positional]),
    ];

    internal static void Inline(HelpTopic topic)
    {
        const string popup = "##ToolboxFeatureHelp";
        ImGui.SameLine();
        ImGui.PushID(topic.Title);
        try
        {
            if (ImGui.SmallButton("?"))
                ImGui.OpenPopup(popup);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"查看「{topic.Title}」的用途和操作步骤");
            if (!ImGui.IsPopupOpen(popup))
                return;

            var scale = ImGui.GetFontSize();
            var width = Math.Clamp(scale * 28, 320f, 560f);
            var maxHeight = Math.Clamp(scale * 25, 260f, 550f);
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0f), new Vector2(width, maxHeight));
            if (ImGui.BeginPopup(popup))
            {
                try
                {
                    ImGui.TextUnformatted(topic.Title);
                    ImGui.Separator();
                    DrawTopic(topic);
                }
                finally { ImGui.EndPopup(); }
            }
        }
        finally { ImGui.PopID(); }
    }

    internal static void DrawManual()
    {
        var visible = ImGui.BeginChild("##ToolboxManual", Vector2.Zero, false);
        try
        {
            if (!visible)
                return;

            ImGui.TextWrapped("展开项目可查看设计目的、操作步骤和相关命令。各设置旁的「?」也可以打开同一份说明。");
            ImGui.Spacing();
            for (var i = 0; i < Sections.Length; i++)
            {
                var (title, topics) = Sections[i];
                if (!ImGui.CollapsingHeader(title, i == 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
                    continue;

                ImGui.PushID(title);
                try
                {
                    foreach (var topic in topics)
                    {
                        if (!ImGui.TreeNode(topic.Title))
                            continue;
                        try { DrawTopic(topic); }
                        finally { ImGui.TreePop(); }
                    }
                }
                finally { ImGui.PopID(); }
            }
        }
        finally { ImGui.EndChild(); }
    }

    private static void DrawTopic(HelpTopic topic)
    {
        ImGui.TextUnformatted("设计目的");
        ImGui.TextWrapped(topic.Purpose);
        ImGui.Spacing();
        ImGui.TextUnformatted("使用方法");
        for (var i = 0; i < topic.Steps.Length; i++)
            ImGui.TextWrapped($"{i + 1}. {topic.Steps[i]}");

        if (!string.IsNullOrEmpty(topic.Scope))
        {
            ImGui.Spacing();
            ImGui.TextUnformatted("适用范围与注意事项");
            ImGui.TextWrapped(topic.Scope);
        }

        if (topic.Commands is { Length: > 0 } commands)
        {
            ImGui.Spacing();
            ImGui.TextUnformatted("相关命令");
            foreach (var command in commands)
                ImGui.TextWrapped(command);
        }
    }
}
