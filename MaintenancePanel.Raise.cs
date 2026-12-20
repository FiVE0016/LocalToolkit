using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static void DrawRaiseManagement(WrathTankTargetAdapter? adapter)
    {
        if (adapter == null)
        {
            ImGui.TextWrapped("复活管理暂不可用，请查看卫月日志。");
            return;
        }

        var manager = adapter.Raises;
        var config = manager.Config;
        var mode = RaisePolicy.Preference(config);
        var enabled = mode.HasValue;
        if (ToolboxUi.Toggle("统一管理复活时的即刻咏唱", ref enabled))
            manager.SetMode(enabled ? !config.ReserveRaiseSwiftcast : null);
        ToolboxHelp.Inline(ToolboxHelp.ReserveRaiseSwiftcast);
        if (manager.Error is { } problem) ImGui.TextWrapped(problem);
        if (!enabled)
        {
            ImGui.TextWrapped("各插件按原设置运行，已记录的外部调整会保留。");
            return;
        }

        var width = ImGui.GetFontSize() * 8;
        if (ToolboxUi.Tab("优先使用即刻", mode == true, width) && mode != true) manager.SetMode(true);
        if (ImGui.GetContentRegionAvail().X > width * 2 + ImGui.GetStyle().ItemSpacing.X) ImGui.SameLine();
        if (ToolboxUi.Tab("不主动用即刻", mode == false, width) && mode != false) manager.SetMode(false);
        ImGui.TextWrapped("仅协调已启用的复活功能。保留手动即刻、输出和已有的瞬发效果。");
        ImGui.TextWrapped(adapter.RaiseSwiftcastStatus);
        ImGui.TextWrapped(manager.WrathStatus);
        ImGui.TextWrapped(manager.BossStatus);
        ImGui.TextWrapped(config.AllianceHealing && config.AllianceRaise
            ? "工具箱跨队复活跟随统一设置，仍遵守读条限制。"
            : "工具箱跨队复活未开启。");

        var rows = config.RaiseSettings;
        if (rows == null || rows.Count == 0) return;
        var overrides = rows.Values.Count(x => x.Previous != null);
        ImGui.Separator();
        if (overrides == 0) ImGui.TextWrapped("未检测到外部调整。");
        else
        {
            ImGui.TextColored(ToolboxUi.Accent, $"保留的外部调整  ·  {overrides} 项");
            ImGui.TextWrapped("切换统一模式不会覆盖以下选项。恢复统一只改变工具箱的处理方式。");
            foreach (var row in rows.Values)
            {
                if (row.Previous == null) continue;
                ImGui.PushID(row.Key);
                try
                {
                    DrawRaiseSetting(row, manager.IsAvailable(row.Key));
                    if (ImGui.SmallButton("恢复统一")) manager.Follow(row.Key);
                }
                finally { ImGui.PopID(); }
            }
        }
        if (ImGui.TreeNode("查看原插件选项"))
        {
            try
            {
                ImGui.TextWrapped("这里列出原插件保存的值。统一管理只在运行时生效，职业共用的选项按整组显示。");
                foreach (var row in rows.Values)
                    if (row.Previous == null) DrawRaiseSetting(row, manager.IsAvailable(row.Key));
            }
            finally { ImGui.TreePop(); }
        }
    }

    private static void DrawRaiseSetting(RaiseSetting row, bool live)
    {
        ImGui.Spacing();
        ImGui.PushTextWrapPos(0);
        try
        {
            ImGui.TextUnformatted($"{row.Plugin}  ·  {row.Option}");
            var value = row.Previous == null ? row.Value : $"{row.Previous} → {row.Value}";
            ImGui.TextUnformatted($"{row.Jobs}  ·  {value}" + (live ? "" : "  ·  上次记录"));
        }
        finally { ImGui.PopTextWrapPos(); }
    }
}
