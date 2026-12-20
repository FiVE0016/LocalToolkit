using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static readonly string?[] tacticalErrors = new string?[ToolboxHelp.TacticalTopics.Length];

    private static void DrawPvpGuardFilters(ToolboxPreferences p)
    {
        DrawCombatOption(p, null, ToolboxHelp.PvpAvoidGuarded, ToolboxHelp.PvpAvoidGuarded.Title,
            static c => c.PvpAvoidGuarded, static (c, v) => c.PvpAvoidGuarded = v, ref tacticalErrors[1]);
        DrawCombatOption(p, null, ToolboxHelp.PvpManualGuard, ToolboxHelp.PvpManualGuard.Title,
            static c => c.PvpManualGuard, static (c, v) => c.PvpManualGuard = v, ref tacticalErrors[2]);
        DrawCombatOption(p, null, ToolboxHelp.PvpBurstAfterGuard, ToolboxHelp.PvpBurstAfterGuard.Title,
            static c => c.PvpBurstAfterGuard, static (c, v) => c.PvpBurstAfterGuard = v, ref tacticalErrors[3]);
    }

    private static void DrawPvpTactics(PvpCombatModule combat)
    {
        var p = combat.Preferences;
        ImGui.TextWrapped(combat.TacticalStatus);
        if (!p.Current.PvpAllSkills)
            ImGui.TextWrapped("要使用全职业斩杀和爆发排序，请先在「职业」开启「全职业自动技能」。");
        if (p.Current.PvpPredictGuard && !p.Current.PvpAutoGuard)
            ImGui.TextWrapped("自动防御已关闭，仅显示危险提示。");
        if (p.Current.PvpSmartFocus && !p.Current.PvpFocusFire)
            ImGui.TextWrapped("在「选敌」开启「跟随队友集火」后才会跟进集火。");
        ToolboxUi.Section("斩杀与生存");
        DrawCombatOption(p, null, ToolboxHelp.PvpExecute, ToolboxHelp.PvpExecute.Title,
            static c => c.PvpExecute, static (c, v) => c.PvpExecute = v, ref tacticalErrors[0]);
        DrawPvpGuardFilters(p);
        DrawCombatOption(p, null, ToolboxHelp.PvpPredictGuard, ToolboxHelp.PvpPredictGuard.Title,
            static c => c.PvpPredictGuard, static (c, v) => c.PvpPredictGuard = v, ref tacticalErrors[4]);
        DrawCombatOption(p, null, ToolboxHelp.PvpFastCadence, ToolboxHelp.PvpFastCadence.Title,
            static c => c.PvpFastCadence, static (c, v) => c.PvpFastCadence = v, ref tacticalErrors[5]);
        ToolboxUi.Section("团战配合");
        DrawCombatOption(p, null, ToolboxHelp.PvpSmartFocus, ToolboxHelp.PvpSmartFocus.Title,
            static c => c.PvpSmartFocus, static (c, v) => c.PvpSmartFocus = v, ref tacticalErrors[6]);
        DrawCombatOption(p, null, ToolboxHelp.PvpSmartBurst, ToolboxHelp.PvpSmartBurst.Title,
            static c => c.PvpSmartBurst, static (c, v) => c.PvpSmartBurst = v, ref tacticalErrors[7]);
        DrawCombatOption(p, null, ToolboxHelp.PvpSmartLimit, ToolboxHelp.PvpSmartLimit.Title,
            static c => c.PvpSmartLimit, static (c, v) => c.PvpSmartLimit = v, ref tacticalErrors[8]);
        ToolboxUi.Section("战场信息与撤退");
        DrawCombatOption(p, null, ToolboxHelp.PvpEnemyWatch, ToolboxHelp.PvpEnemyWatch.Title,
            static c => c.PvpEnemyWatch, static (c, v) => c.PvpEnemyWatch = v, ref tacticalErrors[9]);
        DrawCombatOption(p, null, ToolboxHelp.PvpRetreat, ToolboxHelp.PvpRetreat.Title,
            static c => c.PvpRetreat, static (c, v) => c.PvpRetreat = v, ref tacticalErrors[10]);
        DrawCombatOption(p, null, ToolboxHelp.PvpRadar, ToolboxHelp.PvpRadar.Title,
            static c => c.PvpRadar, static (c, v) => c.PvpRadar = v, ref tacticalErrors[11]);
        DrawCombatOption(p, null, ToolboxHelp.PvpTacticalHud, ToolboxHelp.PvpTacticalHud.Title,
            static c => c.PvpTacticalHud, static (c, v) => c.PvpTacticalHud = v, ref tacticalErrors[12]);
        DrawRadarOptions(combat);
    }
}
