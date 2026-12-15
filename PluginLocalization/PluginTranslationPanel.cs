using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal sealed partial class PluginTranslationManager
{
    private string? saveError;

    internal void Draw()
    {
        if (disposed) return;
        if (!daily.Ready) ImGui.TextWrapped(daily.Status);
        if (ImGui.Button("重新检查兼容性"))
        {
            foreach (var entry in entries)
                if (Enabled(entry)) entry.Recheck = true;
            nextCheck = 0;
        }
        ToolboxHelp.Inline(MaintenanceHelpTopics.Translations);
        if (saveError != null) ImGui.TextWrapped(saveError);
        ImGui.Spacing();
        ImGui.TextWrapped("开关只控制工具箱提供的中文。WrathCombo 的界面汉化和资源补译共用一个开关，跟随卫月的简体中文设置。");
        DrawGroup("界面汉化", Kind.Interface);
        DrawGroup("简中补译", Kind.Supplement);
        if (ToolboxUi.Header("原生中文"))
            ImGui.TextWrapped(string.Join("  ·  ", entries.Where(e => e.Category == Kind.Native).Select(e => e.Name)));
        if (ToolboxUi.Header("预留接口"))
        {
            ImGui.TextWrapped("以下插件仅预留接入位置，工具箱不会改动它们的文字。");
            ImGui.TextWrapped(string.Join("  ·  ", entries.Where(e => e.Category == Kind.Reserved).Select(e => e.Name)));
        }
    }

    private void DrawGroup(string title, Kind category)
    {
        if (ToolboxUi.Jump is { Page: ToolPage.Languages } target && entries.Any(e => e.Category == category &&
                MaintenanceHelpTopics.TranslationOptions.GetValueOrDefault(e.Id) == target.Topic))
            ImGui.SetNextItemOpen(true, ImGuiCond.Always);
        if (!ToolboxUi.Header(title, ImGuiTreeNodeFlags.DefaultOpen)) return;
        if (!ImGui.BeginTable("##" + title, 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp)) return;
        try
        {
            ImGui.TableSetupColumn("插件", ImGuiTableColumnFlags.WidthStretch, 0.48f);
            ImGui.TableSetupColumn("状态", ImGuiTableColumnFlags.WidthStretch, 0.52f);
            foreach (var entry in entries)
            {
                if (entry.Category != category) continue;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var enabled = Enabled(entry);
                if (ToolboxUi.Toggle(entry.Name, ref enabled, "translation." + entry.Id))
                {
                    try { SetEnabled(entry, enabled); saveError = null; }
                    catch (Exception error)
                    {
                        enabled = Enabled(entry);
                        saveError = "设置保存失败，已保留原选项。";
                        log.Warning(error, "[插件汉化] 无法保存 {Plugin} 的开关。", entry.Id);
                    }
                }
                if (entry.Provider != null && ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{entry.Name}  {entry.Provider.GetName().Version}");
                if (MaintenanceHelpTopics.TranslationOptions.TryGetValue(entry.Id, out var topic))
                    ToolboxHelp.Inline(topic);
                ImGui.TableNextColumn();
                if (!enabled) ImGui.TextDisabled("已关闭");
                else if (entry.Category == Kind.Interface && !daily.Ready) ImGui.TextDisabled("等待联动");
                else if (entry.Recheck) ImGui.TextUnformatted("正在检查…");
                else if (entry.Failure != null) ImGui.TextWrapped(entry.Failure);
                else if (entry.Translation is { } translation)
                {
                    ImGui.TextWrapped(translation.Status);
                    if (translation.Unmatched.Count != 0 && ImGui.TreeNode("查看未匹配项目###missing." + entry.Id))
                    {
                        try { foreach (var item in translation.Unmatched) ImGui.TextWrapped(item); }
                        finally { ImGui.TreePop(); }
                    }
                }
                else ImGui.TextDisabled("等待插件加载");
            }
        }
        finally { ImGui.EndTable(); }
    }
}
