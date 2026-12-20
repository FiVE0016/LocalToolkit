namespace LocalToolkit;

internal enum ToolPage { Pvp, Combat, Windows, Items, Languages, Launcher, Maintenance, Manual }

// Index the existing help registry. There is only one description, command
// list and set of options regardless of whether a user arrives via search.
internal sealed record ToolLink(HelpTopic Topic, string Section, ToolPage Page, int WindowTab,
    string? Header)
{
    internal static readonly ToolLink[] All = ToolboxHelp.Sections.SelectMany(section =>
        section.Topics.Select(t => Create(section.Title, t))).ToArray();

    internal bool Matches(string word) => Topic.Title.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        Section.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        Topic.Purpose.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        Topic.Commands?.Any(c => c.Contains(word, StringComparison.OrdinalIgnoreCase)) == true ||
        Topic.Steps.Any(s => s.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static ToolLink Create(string section, HelpTopic t)
    {
        if (section.StartsWith("PvP", StringComparison.Ordinal)) return new(t, section, ToolPage.Pvp, 0, null);
        if (section.StartsWith("战斗", StringComparison.Ordinal))
        {
            var header = t == ToolboxHelp.IncomingAutoTarget ? "受击选敌" :
                t == ToolboxHelp.MovementCast ? "移动与咏唱协调" :
                t == ToolboxHelp.SheathedAutomation ? "收刀暂停" :
                t == ToolboxHelp.JobGaugesBehindUi ? "职业量谱置底" :
                t == ToolboxHelp.QuickPanelOnTop ? "快捷面板置顶" :
                t == ToolboxHelp.WrathTankTarget ? "坦克仇恨与移动选敌" :
                t == ToolboxHelp.TankStance || t == ToolboxHelp.Sprint || t == ToolboxHelp.SheathedSprint ? "盾姿与冲刺" :
                t == ToolboxHelp.ReserveInvulnerability ? "保留坦克无敌" :
                t == ToolboxHelp.PveAutoAttack || t == ToolboxHelp.InvincibleTarget ||
                    t == ToolboxHelp.HpFloor || t == ToolboxHelp.BlockedSight ? "战斗目标" :
                section == "战斗 · 选敌与循环" ? "手动目标优先" : section.Split(" · ")[^1];
            return new(t, section, ToolPage.Combat, 0, header);
        }
        if (section == "道具与收纳")
            return new(t, section, ToolPage.Items, 0,
                t == MaintenanceHelpTopics.MarketHover || t == MaintenanceHelpTopics.MarketSplitQuality ? "国服比价" :
                t == MaintenanceHelpTopics.BestGearset ? "套装更新" :
                t == MaintenanceHelpTopics.Dresser ? "投影柜" :
                t == MaintenanceHelpTopics.Potions || t == MaintenanceHelpTopics.PotionDutyOnly ||
                t == MaintenanceHelpTopics.PotionCombatOnly ? "自动喝药" : "收藏柜");
        if (section == "插件速启") return new(t, section, ToolPage.Launcher, 0, null);
        if (section == "插件汉化") return new(t, section, ToolPage.Languages, 0, null);
        if (section.StartsWith("维护", StringComparison.Ordinal))
            return new(t, section, ToolPage.Maintenance, 0,
                t == MaintenanceHelpTopics.DailyCompatibility ? "Daily Routines 兼容" :
                t == MaintenanceHelpTopics.Idle ? "防挂机登出" :
                t == MaintenanceHelpTopics.Session || t == MaintenanceHelpTopics.ExitCountdown ||
                t == MaintenanceHelpTopics.DeveloperModeNotice ? "启动与退出" :
                t == MaintenanceHelpTopics.Squadron ? "分队号令栏" :
                t == MaintenanceHelpTopics.RepoAuto || t == MaintenanceHelpTopics.RepoRetry ? "插件仓库" :
                t == MaintenanceHelpTopics.Positional ? null : "插件图标");
        if (t == WindowHelpTopics.ResizeFeedback || t == WindowHelpTopics.FrameStats ||
            t == WindowHelpTopics.MonitorRefresh || t == WindowHelpTopics.ResizeTrace)
            return new(t, section, ToolPage.Maintenance, 0, "窗口诊断");
        var behavior = section == "窗口行为与诊断" || t == WindowHelpTopics.ConfirmGroupClose ||
            t == WindowHelpTopics.HideToCorner || t == WindowHelpTopics.ExpandCorner ||
            t == WindowHelpTopics.CornerButtonHoverOnly;
        return new(t, section, ToolPage.Windows, t == WindowHelpTopics.Ordering ? 2 : behavior ? 1 : 0, null);
    }
}
