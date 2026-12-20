using Dalamud.Bindings.ImGui;
using LocalToolkit.MovementCast;
using LocalToolkit.WinMan;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static string? gaugeSaveError;
    private static string? panelSaveError;
    private static string? aoeSaveError;
    private static string? developerNoticeSaveError;
    private static string? marketHoverError, marketSplitError;
    private static string? gearsetSaveError;
    private static string? bossPvpSaveError;
    private static string? bossFollowSaveError;
    private static string? pveAutoAttackSaveError;
    private static string? allianceHealingSaveError, allianceCleanseSaveError, allianceRaiseSaveError;
    private static string? allianceExtraHealsSaveError, allianceHealToFullSaveError;
    private static int? allianceHealingThresholdEdit;

    internal static void DrawCombat(TargetPriorityModule? targetPriority, SheathedAutomationModule? sheathedAutomation,
        IncomingAutoTargetModule incomingAutoTarget, MovementCastModule? movementCast, WrathTankTargetAdapter? wrathTankTarget,
        PlayerUtilityModule? playerUtility, DailyStartup daily, MeleePositionalModule? positional = null,
        JobGaugeLayerModule? gauges = null, CliffGuardModule? cliffs = null,
        QuickPanelLayerModule? quickPanel = null, AoePositionModule? areaPosition = null)
    {
        if (!daily.Ready) ImGui.TextWrapped(daily.Status);
        if (ToolboxUi.Header("受击选敌"))
        {
            var available = incomingAutoTarget.TryGetEnabled(out var enabled);
            ImGui.BeginDisabled(!available);
            if (ToolboxUi.Toggle("受击时自动选中攻击者", ref enabled)) incomingAutoTarget.SetEnabled(enabled);
            ImGui.EndDisabled();
            ToolboxHelp.Inline(ToolboxHelp.IncomingAutoTarget);
            if (incomingAutoTarget.Status is { } error) ImGui.TextWrapped(error);
            else if (!available) ImGui.TextWrapped("进入角色后可修改游戏设置。");
        }

        if (ToolboxUi.Header("BossMod 联动"))
        {
            DrawCombatOption(targetPriority?.Preferences, targetPriority?.PvpBossStatus, ToolboxHelp.BossPvpTarget,
                "PvP 时暂停 BossMod 自动选敌", static c => c.PauseBossTargetInPvp,
                static (c, value) => c.PauseBossTargetInPvp = value, ref bossPvpSaveError);
            DrawCombatOption(targetPriority?.Preferences, targetPriority?.LoginFollowStatus, ToolboxHelp.BossLoginFollow,
                "登录后让 BossMod 跟随自己", static c => c.BossFollowSelfOnLogin,
                static (c, value) => c.BossFollowSelfOnLogin = value, ref bossFollowSaveError);
        }

        if (ToolboxUi.Header("移动与咏唱协调"))
        {
            if (movementCast != null)
            {
                var enabled = movementCast.Enabled;
                if (ToolboxUi.Toggle("移动或躲避时推迟自动读条", ref enabled)) movementCast.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.MovementCast);
                ImGui.TextWrapped(movementCast.Status);
            }
            else
            {
                ImGui.TextWrapped("移动与咏唱协调未加载，请查看卫月日志。");
                ToolboxHelp.Inline(ToolboxHelp.MovementCast);
            }
        }

        if (ToolboxUi.Header("近战自动身位"))
            MeleePositionalPanel.Draw(positional);

        if (ToolboxUi.Header("群攻自动站位"))
            DrawCombatOption(areaPosition?.Preferences, areaPosition?.Status, ToolboxHelp.AutoAoePosition,
                "让 BossMod 自动调整站位以命中更多敌人", static c => c.AutoAoePosition,
                static (c, value) => c.AutoAoePosition = value, ref aoeSaveError);

        if (ToolboxUi.Header("悬崖保护"))
            DrawCliffs(cliffs);

        if (ToolboxUi.Header("职业量谱置底"))
            DrawCombatOption(gauges?.Preferences, gauges?.Status, ToolboxHelp.JobGaugesBehindUi,
                "将职业量谱放在其他游戏界面下方", static c => c.JobGaugesBehindUi,
                static (c, value) => c.JobGaugesBehindUi = value, ref gaugeSaveError);

        if (ToolboxUi.Header("快捷面板置顶"))
            DrawCombatOption(quickPanel?.Preferences, quickPanel?.Status, ToolboxHelp.QuickPanelOnTop,
                "尝试将快捷面板放在消息窗口上方", static c => c.QuickPanelOnTop,
                static (c, value) => c.QuickPanelOnTop = value, ref panelSaveError);

        if (ToolboxUi.Header("收刀暂停"))
        {
            if (sheathedAutomation != null)
            {
                var enabled = sheathedAutomation.Enabled;
                if (ToolboxUi.Toggle("收刀时暂停自动操作", ref enabled)) sheathedAutomation.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.SheathedAutomation);
                ImGui.TextWrapped(sheathedAutomation.Status);
            }
            else
            {
                ImGui.TextWrapped("收刀暂停未加载，请查看卫月日志。");
                ToolboxHelp.Inline(ToolboxHelp.SheathedAutomation);
            }
        }

        if (ToolboxUi.Header("手动目标优先"))
        {
            if (targetPriority != null)
            {
                var enabled = targetPriority.Enabled;
                if (ToolboxUi.Toggle("启用手动目标优先", ref enabled))
                    targetPriority.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.TargetPriority);
                var support = targetPriority.PartySupportPriority;
                ImGui.BeginDisabled(!enabled);
                if (ToolboxUi.Toggle("选中队友时优先支援并继续攻击", ref support))
                    targetPriority.SetPartySupportPriority(support);
                ImGui.EndDisabled();
                ToolboxHelp.Inline(ToolboxHelp.PartySupport);
                if (enabled && support)
                    ImGui.TextWrapped("治疗职业按循环设置优先治疗。其他职业会主动给队友使用单体增益和减伤，可能消耗自己的防御资源。");
                var unlockOnDeath = targetPriority.UnlockOnTargetDeath;
                if (ToolboxUi.Toggle("目标死亡后自动解除锁定", ref unlockOnDeath))
                    targetPriority.SetUnlockOnTargetDeath(unlockOnDeath);
                ToolboxHelp.Inline(ToolboxHelp.TargetDeathRelease);
                if (wrathTankTarget != null)
                {
                    var singleTarget = wrathTankTarget.ManualSingleTargetOnly;
                    if (ToolboxUi.Toggle("让 WrathCombo 对锁定目标使用单体循环", ref singleTarget))
                        wrathTankTarget.SetManualSingleTargetOnly(singleTarget);
                    ToolboxHelp.Inline(ToolboxHelp.SingleTarget);
                }
                if (ImGui.Button("锁定当前目标"))
                    targetPriority.LockCurrent();
                ImGui.SameLine();
                if (ImGui.Button("解除锁定"))
                    targetPriority.ReleaseCurrent();
                ToolboxHelp.Inline(ToolboxHelp.ManualLock);
                ImGui.TextWrapped(targetPriority.Status);
            }
            else
            {
                ImGui.TextWrapped("手动目标优先功能未加载，请查看卫月日志。");
                ToolboxHelp.Inline(ToolboxHelp.TargetPriority);
            }
        }

        if (ToolboxUi.Header("复活统一管理"))
            DrawRaiseManagement(wrathTankTarget);

        if (ToolboxUi.Header("跨小队自动治疗"))
        {
            var preferences = targetPriority?.Preferences;
            DrawCombatOption(preferences,
                "仅限标准 24 人团本，需开启 WrathCombo 自动治疗。本队优先，以下选项仅在总开关开启时生效。",
                ToolboxHelp.AllianceHealing, "启用跨小队自动治疗", static c => c.AllianceHealing,
                static (c, value) => c.AllianceHealing = value, ref allianceHealingSaveError);
            if (preferences != null)
            {
                DrawCombatOption(preferences, null, ToolboxHelp.AllianceCleanse, "跨队自动康复",
                    static c => c.AllianceCleanse, static (c, value) => c.AllianceCleanse = value, ref allianceCleanseSaveError);
                DrawCombatOption(preferences, null, ToolboxHelp.AllianceRaise, "跨队自动复活",
                    static c => c.AllianceRaise, static (c, value) => c.AllianceRaise = value, ref allianceRaiseSaveError);
                DrawCombatOption(preferences, null, ToolboxHelp.AllianceExtraHeals, "使用更多单体治疗",
                    static c => c.AllianceExtraHeals, static (c, value) => c.AllianceExtraHeals = value, ref allianceExtraHealsSaveError);
                DrawPvpThreshold(preferences, ToolboxHelp.AllianceHealingThreshold,
                    preferences.Current.AllianceHealingThreshold, 1, 100, static (c, value) => c.AllianceHealingThreshold = value,
                    ref allianceHealingThresholdEdit, ref allianceHealingSaveError);
                DrawCombatOption(preferences, null, ToolboxHelp.AllianceHealToFull, "触发后补至满血",
                    static c => c.AllianceHealToFull, static (c, value) => c.AllianceHealToFull = value, ref allianceHealToFullSaveError);
                if (preferences.Current.AllianceHealing && wrathTankTarget?.PartySupport?.AllianceReceipts is { } receipts)
                {
                    ImGui.TextWrapped($"本次加载 · 已提交 / 收到效果    治疗 {receipts.Submitted}/{receipts.Confirmed}    " +
                        $"康复 {receipts.CleanseSubmitted}/{receipts.CleanseConfirmed}    复活 {receipts.RaiseSubmitted}/{receipts.RaiseConfirmed}");
                }
            }
        }

        if (ToolboxUi.Header("坦克仇恨与移动选敌"))
        {
            if (wrathTankTarget != null)
            {
                var enabled = wrathTankTarget.Enabled;
                if (ToolboxUi.Toggle("盾姿开启时优先补仇恨", ref enabled))
                    wrathTankTarget.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.WrathTankTarget);
                ImGui.TextWrapped(wrathTankTarget.Status);
            }
            else
            {
                ImGui.TextWrapped("坦克移动选敌未加载，请查看卫月日志。");
                ToolboxHelp.Inline(ToolboxHelp.WrathTankTarget);
            }
        }

        if (playerUtility != null && ToolboxUi.Header("盾姿与冲刺"))
        {
            var enterDuty = playerUtility.AutoTankStance;
            if (ToolboxUi.Toggle("坦克进入 PvE 副本时自动开盾姿", ref enterDuty))
                playerUtility.SetAutoTankStance(enterDuty);
            ToolboxHelp.Inline(ToolboxHelp.TankStance);
            var sprint = playerUtility.AutoSprint;
            if (ToolboxUi.Toggle("PvE 非战斗时移动自动冲刺", ref sprint))
                playerUtility.SetAutoSprint(sprint);
            ToolboxHelp.Inline(ToolboxHelp.Sprint);
            var sheathedOnly = playerUtility.SprintOnlyWhenSheathed;
            ImGui.BeginDisabled(!sprint);
            if (ToolboxUi.Toggle("仅在收刀状态下自动冲刺", ref sheathedOnly))
                playerUtility.SetSprintOnlyWhenSheathed(sheathedOnly);
            ImGui.EndDisabled();
            ToolboxHelp.Inline(ToolboxHelp.SheathedSprint);
        }

        if (ToolboxUi.Header("坦克无敌治疗"))
            DrawTankHealing(wrathTankTarget?.TankHealing);
        if (ToolboxUi.Header("致死保护"))
            DrawLethalGuard(wrathTankTarget);

        if (ToolboxUi.Header("保留坦克无敌"))
        {
            if (targetPriority != null)
            {
                var reserve = targetPriority.ReserveTankInvulnerability;
                if (ToolboxUi.Toggle("阻止 WrathCombo 和 BossMod 自动开无敌", ref reserve))
                    targetPriority.SetReserveTankInvulnerability(reserve);
                ToolboxHelp.Inline(ToolboxHelp.ReserveInvulnerability);
                ImGui.TextWrapped("仅限制下方已接入的自动循环。工具箱的「致死保护」独立生效，手动施放始终保留。");
                if (reserve)
                {
                    var wrathStatus = wrathTankTarget?.TankInvulnerabilityProtectionReady == true ? "已接入" : "未接入";
                    var bossStatus = targetPriority.TankInvulnerabilityBossReady ? "已接入" : "未接入";
                    ImGui.TextUnformatted($"WrathCombo {wrathStatus} · BossMod {bossStatus}");
                }
            }
            else
            {
                ImGui.TextWrapped("保留坦克无敌未加载，请查看卫月日志。");
            }
        }

        if (ToolboxUi.Header("战斗目标"))
        {
            DrawCombatOption(targetPriority?.Preferences,
                targetPriority?.Preferences.Current.PveAutoAttack == true ? targetPriority.AutoAttackStatus : null,
                ToolboxHelp.PveAutoAttack, "PvE 自动普攻", static c => c.PveAutoAttack,
                static (c, value) => c.PveAutoAttack = value, ref pveAutoAttackSaveError);
            if (wrathTankTarget != null)
            {
                var invincible = wrathTankTarget.InvincibleEnabled;
                if (ToolboxUi.Toggle("处理无敌目标", ref invincible))
                    wrathTankTarget.SetInvincible(invincible);
                ToolboxHelp.Inline(ToolboxHelp.InvincibleTarget);
                var floor = wrathTankTarget.FloorEnabled;
                if (ToolboxUi.Toggle("跳过零血和锁血怪物", ref floor))
                    wrathTankTarget.SetFloor(floor);
                ToolboxHelp.Inline(ToolboxHelp.HpFloor);
                if (floor && wrathTankTarget.FloorCount > 0)
                    ImGui.TextWrapped($"已跳过 {wrathTankTarget.FloorCount} 个锁血目标，血量变化后自动恢复。");
                var approach = wrathTankTarget.ApproachEnabled;
                if (ToolboxUi.Toggle("视线受阻时自动接近", ref approach))
                    wrathTankTarget.SetApproach(approach);
                ToolboxHelp.Inline(ToolboxHelp.BlockedSight);
                DrawTwoEnemyMode(wrathTankTarget);
                ImGui.TextWrapped(wrathTankTarget.Status);
            }
            else
            {
                ImGui.TextWrapped("战斗选敌未加载，请查看卫月日志。");
            }
        }

    }

    private static string? cliffSaveError;
    private static uint selectedDash = 94;

    private static DashDirection? DrawDashDirection(CliffGuardModule cliffs, Configuration config)
    {
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 15);
        if (ImGui.BeginCombo("位移技能", cliffs.DashName(selectedDash)))
        {
            foreach (var action in CliffDash.DirectionalActions)
            {
                if (ImGui.Selectable(cliffs.DashName(action), action == selectedDash))
                    selectedDash = action;
            }
            ImGui.EndCombo();
        }
        var current = config.DirectionFor(selectedDash);
        DashDirection? next = null;
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 15);
        if (ImGui.BeginCombo("位移方向判断", CliffGuardModule.DirectionName(current)))
        {
            foreach (var mode in Enum.GetValues<DashDirection>())
            {
                if (ImGui.Selectable(CliffGuardModule.DirectionName(mode), mode == current) && mode != current)
                    next = mode;
            }
            ImGui.EndCombo();
        }
        ToolboxHelp.Inline(ToolboxHelp.CliffDashDirections);
        var distance = CliffDash.FacingDistance(selectedDash);
        var original = distance > 0 ? "角色前方" : "角色后方";
        ImGui.TextWrapped($"原方向为{original} {Math.Abs(distance)} 米。按技能分别保存，只影响落点预测。");
        if (cliffs.IsUnavailable(selectedDash))
            ImGui.TextWrapped("预计落点危险，已暂时禁用此技能。落点安全后自动解除限制。");
        return next;
    }

    private static void DrawCliffs(CliffGuardModule? cliffs)
    {
        if (cliffs == null)
        {
            ImGui.TextWrapped("悬崖保护未加载，请查看卫月日志。");
            ToolboxHelp.Inline(ToolboxHelp.CliffGuard);
            return;
        }
        var config = cliffs.Preferences.Current;
        var enabled = config.CliffGuard;
        var outsideCombat = config.CliffGuardOutOfCombat;
        var probe = config.CliffGuardProbe;
        var manual = config.CliffGuardManual;
        var dash = config.CliffGuardDash;
        var changed = ToolboxUi.Toggle("启用悬崖保护", ref enabled);
        ToolboxHelp.Inline(ToolboxHelp.CliffGuard);
        ImGui.Indent();
        ImGui.BeginDisabled(!enabled);
        changed |= ToolboxUi.Toggle("非战斗时也生效", ref outsideCombat);
        ToolboxHelp.Inline(ToolboxHelp.CliffGuardOutOfCombat);
        changed |= ToolboxUi.Toggle("探测前方地面和位移落点", ref probe);
        ToolboxHelp.Inline(ToolboxHelp.CliffGuardProbe);
        changed |= ToolboxUi.Toggle("同时拦截手动移动", ref manual);
        ToolboxHelp.Inline(ToolboxHelp.CliffGuardManual);
        changed |= ToolboxUi.Toggle("拦截危险位移技能", ref dash);
        ToolboxHelp.Inline(ToolboxHelp.CliffGuardDash);
        DashDirection? direction = null;
        if (dash)
        {
            ImGui.Indent();
            direction = DrawDashDirection(cliffs, config);
            ImGui.Unindent();
        }
        ImGui.EndDisabled();
        ImGui.Unindent();
        if (changed || direction.HasValue)
        {
            try
            {
                cliffs.Preferences.Update(next =>
                {
                    next.CliffGuard = enabled;
                    next.CliffGuardOutOfCombat = outsideCombat;
                    next.CliffGuardProbe = probe;
                    next.CliffGuardManual = manual;
                    next.CliffGuardDash = dash;
                    if (direction == DashDirection.Game) next.CliffDashDirections.Remove(selectedDash);
                    else if (direction is { } value) next.CliffDashDirections[selectedDash] = value;
                });
                cliffSaveError = null;
            }
            catch (Exception error) { cliffSaveError = $"保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}"; }
        }
        ImGui.TextWrapped("已登记的场地按边界拦截。其他讨伐战和大型任务可通过地面探测识别悬空处。强制击退、场外有地面的致死区域仍需自行避让。");
        ImGui.TextWrapped(cliffs.Status);
        if (enabled && cliffs.FloorStatus is { } floor) ImGui.TextWrapped(floor);
        if (enabled && dash) ImGui.TextWrapped(cliffs.DashStatus);
        if (cliffSaveError != null) ImGui.TextWrapped(cliffSaveError);
    }

    private static void DrawCombatOption(ToolboxPreferences? preferences, string? status, HelpTopic help,
        string label, Func<Configuration, bool> read, Action<Configuration, bool> write, ref string? saveError)
    {
        if (preferences == null)
        {
            ImGui.TextWrapped($"{help.Title}未加载，请查看卫月日志。");
            ToolboxHelp.Inline(help);
            return;
        }

        var enabled = read(preferences.Current);
        if (ToolboxUi.Toggle(label, ref enabled))
        {
            try
            {
                preferences.Update(next => write(next, enabled));
                saveError = null;
            }
            catch (Exception error)
            {
                saveError = $"{help.Title}设置保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
            }
        }
        ToolboxHelp.Inline(help);
        ImGui.PushTextWrapPos(0f);
        try
        {
            if (status != null) ImGui.TextUnformatted(status);
            if (saveError != null) ImGui.TextUnformatted(saveError);
        }
        finally { ImGui.PopTextWrapPos(); }
    }

    private static void DrawTwoEnemyMode(WrathTankTargetAdapter adapter)
    {
        var current = adapter.TwoEnemyMode;
        var label = current switch
        {
            TwoEnemySingleTargetMode.Nearest => "打最近的敌人",
            TwoEnemySingleTargetMode.LowestHp => "打剩余 HP 最少的敌人",
            _ => "关闭",
        };
        if (ImGui.BeginCombo("两只敌人持续 5 秒后切单体", label))
        {
            if (ImGui.Selectable("关闭", current == TwoEnemySingleTargetMode.Off))
                adapter.SetTwoEnemyMode(TwoEnemySingleTargetMode.Off);
            if (ImGui.Selectable("打最近的敌人", current == TwoEnemySingleTargetMode.Nearest))
                adapter.SetTwoEnemyMode(TwoEnemySingleTargetMode.Nearest);
            if (ImGui.Selectable("打剩余 HP 最少的敌人", current == TwoEnemySingleTargetMode.LowestHp))
                adapter.SetTwoEnemyMode(TwoEnemySingleTargetMode.LowestHp);
            ImGui.EndCombo();
        }
        ToolboxHelp.Inline(ToolboxHelp.TwoEnemies);
        ImGui.TextWrapped("WrathCombo 自动选敌时，候选必须连续 5 秒只有同两只敌人。坦克还需同时拉稳两只。手动锁定优先。");
    }

    internal static void DrawItems(AutoPotionModule? autoPotion, GlamourOutfitModule? glamourOutfits,
        CabinetAutoStore? cabinetAutoStore, ToolboxPreferences preferences, AutoGearsetModule? autoGearset,
        MarketPriceModule? marketPrices)
    {
        if (ToolboxUi.Header("国服比价"))
        {
            DrawCombatOption(preferences, null, MaintenanceHelpTopics.MarketHover,
                MaintenanceHelpTopics.MarketHover.Title, static c => c.MarketHover,
                static (c, v) => c.MarketHover = v, ref marketHoverError);
            DrawCombatOption(preferences, null, MaintenanceHelpTopics.MarketSplitQuality,
                MaintenanceHelpTopics.MarketSplitQuality.Title, static c => c.MarketSplitQuality,
                static (c, v) => c.MarketSplitQuality = v, ref marketSplitError);
            ImGui.TextWrapped("按国服所有大区的在售单价排序。同价挂单保留，报价来自 Universalis，可能有延迟。");
            if (marketPrices == null) ImGui.TextWrapped("国服比价未加载，请查看卫月日志。");
        }

        if (ToolboxUi.Header("套装更新"))
        {
            var enabled = preferences.Current.AutoBestGearset;
            if (ToolboxUi.Toggle("切换套装后自动装备最强装备并更新套装", ref enabled))
            {
                try
                {
                    preferences.Update(next => next.AutoBestGearset = enabled);
                    gearsetSaveError = null;
                }
                catch (Exception error) { gearsetSaveError = $"设置保存失败。{DiagnosticPrivacy.Error(error)}"; }
            }
            ToolboxHelp.Inline(MaintenanceHelpTopics.BestGearset);
            ImGui.TextWrapped("只从身上和兵装库选装备。即使没有升级，投影、染色或魔晶石等变化也会更新到当前套装。");
            if (gearsetSaveError != null) ImGui.TextWrapped(gearsetSaveError);
            if (autoGearset == null) ImGui.TextWrapped("套装更新未加载，请查看卫月日志。");
            else if (enabled) ImGui.TextWrapped(autoGearset.Status);
        }

        if (ToolboxUi.Header("自动喝药"))
        {
            if (autoPotion is { Available: true })
            {
                var enabled = autoPotion.Enabled;
                if (ToolboxUi.Toggle("缺血时自动使用恢复药", ref enabled))
                    autoPotion.SetEnabled(enabled);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Potions);
                var dutyOnly = autoPotion.DutyOnly;
                if (ToolboxUi.Toggle("仅限副本内自动喝药", ref dutyOnly))
                    autoPotion.SetDutyOnly(dutyOnly);
                ToolboxHelp.Inline(MaintenanceHelpTopics.PotionDutyOnly);
                var combatOnly = autoPotion.CombatOnly;
                if (ToolboxUi.Toggle("仅在战斗中自动喝药", ref combatOnly))
                    autoPotion.SetCombatOnly(combatOnly);
                ToolboxHelp.Inline(MaintenanceHelpTopics.PotionCombatOnly);
                if (enabled && combatOnly && dutyOnly)
                    ImGui.TextWrapped("只在副本战斗中自动喝药，开战前和脱战后保留恢复药。");
                ImGui.TextWrapped($"缺少的 HP 达到单瓶预计回复量的 {AutoPotionPlanner.MinimumUsefulPercent}% 才考虑这瓶药。优先选能回满且溢出最少的药，否则选回复量最大的药。");
            }
            else
            {
                ImGui.TextWrapped("自动喝药不可用，请查看卫月日志。");
            }
        }

        if (ToolboxUi.Header("投影柜"))
        {
            if (glamourOutfits is { } outfits)
            {
                var enabled = outfits.Enabled;
                if (ToolboxUi.Toggle("打开投影柜时自动整理", ref enabled))
                    outfits.SetEnabled(enabled);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Dresser);
                ImGui.TextWrapped("先尝试把可收藏的散件和套装部件取回背包。要收藏这些装备，还需另开收藏柜。");
                ImGui.TextWrapped("再用背包中符合条件、不可收藏的部件新建或补齐投影套装。每件消耗一个幻象棱晶。");
                ImGui.TextWrapped(outfits.Status);
            }
            else
            {
                ImGui.TextWrapped("投影柜功能未加载，请查看卫月日志。");
            }
        }

        if (ToolboxUi.Header("收藏柜"))
        {
            if (cabinetAutoStore is { } cabinet)
            {
                var enabled = cabinet.Enabled;
                if (ToolboxUi.Toggle("打开收藏柜时自动收藏", ref enabled))
                    cabinet.SetEnabled(enabled);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Cabinet);
                var includeModified = cabinet.IncludeModified;
                ImGui.BeginDisabled(!enabled);
                if (ToolboxUi.Toggle("也收藏会清除装备附加状态的物品", ref includeModified))
                    cabinet.SetIncludeModified(includeModified);
                ImGui.EndDisabled();
                ToolboxHelp.Inline(MaintenanceHelpTopics.CabinetModified);
                ImGui.TextWrapped("默认跳过附带状态的装备。勾选第二项后，收藏可能清除染色、投影、魔晶石、队徽和精炼度。已装备或登记在职业套装中的装备仍会跳过。");
                ImGui.TextWrapped(cabinet.Status);
            }
            else
            {
                ImGui.TextWrapped("收藏柜功能未加载，请查看卫月日志。");
            }
        }

    }

    internal static void DrawMaintenance(RetryModule? retry, IconFixModule? icons, SquadronHide? squadron,
        InstallerIconRepair installerIcons, IdleKeepAlive? idle, SessionShortcuts? session, DailyStartup daily,
        DeveloperModeNotice? developerModeNotice)
    {
        if (ToolboxUi.Header("Daily Routines 兼容", daily.Maintenance
                ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
        {
            ImGui.TextWrapped(daily.Status);
            var maintenance = daily.Maintenance;
            if (ToolboxUi.Toggle("安装与更新模式", ref maintenance)) daily.SetMaintenance(maintenance);
            ToolboxHelp.Inline(MaintenanceHelpTopics.DailyCompatibility);
            if (daily.Maintenance && daily.Ready)
                ImGui.TextWrapped("请完整退出并重启游戏。当前进程已经允许联动，单独重载工具箱无法清除影响。");
            else if (daily.Maintenance)
                ImGui.TextWrapped("确认 Daily 模块列表正常后，取消勾选即可恢复界面汉化和战斗联动。");
            else
                ImGui.TextWrapped("正常启动无需勾选。要安装、更新或重新启用 Daily，请先勾选并重启游戏，完成后取消勾选。");
            if (daily.SaveError != null) ImGui.TextWrapped(daily.SaveError);
        }

        if (ToolboxUi.Header("启动与退出"))
        {
            if (session != null)
            {
                var skipIntro = session.SkipIntro;
                if (ToolboxUi.Toggle("启动时尝试跳过开屏并点击「开始」", ref skipIntro))
                    session.SetSkipIntro(skipIntro);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Session);
                ImGui.TextWrapped("仅在游戏启动时操作一次，保留选角和登录提示。按住 Shift 可临时跳过自动操作。");
                var skipCountdown = session.SkipCountdown;
                if (ToolboxUi.Toggle("确认退出游戏后尝试跳过倒计时", ref skipCountdown))
                    session.SetSkipCountdown(skipCountdown);
                ToolboxHelp.Inline(MaintenanceHelpTopics.ExitCountdown);
                ImGui.TextWrapped("保留退出确认。返回标题画面、战斗中、副本内和排队时沿用原流程。");
                ImGui.TextWrapped(session.Status);
            }
            else
                ImGui.TextWrapped("启动与退出功能未加载，请查看卫月日志。");
            DrawCombatOption(developerModeNotice?.Preferences,
                "仅隐藏聊天栏里的「启用了开发者模式」通知。开发者模式仍然开启，其他提示照常显示。",
                MaintenanceHelpTopics.DeveloperModeNotice, "隐藏开发者模式提示",
                static c => c.HideDeveloperModeNotice, static (c, v) => c.HideDeveloperModeNotice = v,
                ref developerNoticeSaveError);
        }

        if (idle != null && ToolboxUi.Header("防挂机登出"))
        {
            var enabled = idle.Enabled;
            if (ToolboxUi.Toggle("闲置时向游戏窗口短按左 Ctrl", ref enabled))
                idle.SetEnabled(enabled);
            ToolboxHelp.Inline(MaintenanceHelpTopics.Idle);
            ImGui.TextWrapped("尝试减少闲置登出。模拟按键可能影响同时按下的快捷键。");
        }

        if (ToolboxUi.Header("插件图标"))
        {
            if (icons != null)
            {
                var automatic = icons.AutoEnabled;
                if (ToolboxUi.Toggle("自动补齐缺失图标", ref automatic))
                    icons.ConfigureAutomatic(automatic);
                ToolboxHelp.Inline(MaintenanceHelpTopics.IconsAuto);
                if (ImGui.Button("补齐缺失图标"))
                    icons.RequestNow();
                ToolboxHelp.Inline(MaintenanceHelpTopics.IconsFill);
                ImGui.SameLine();
            }
            if (ImGui.Button("重读开发插件本地图标"))
                installerIcons.Request();
            ToolboxHelp.Inline(MaintenanceHelpTopics.IconsReload);
            if (icons != null)
                ImGui.TextWrapped(icons.StatusText);
            ImGui.TextWrapped(installerIcons.Status);
        }

        if (ToolboxUi.Header("插件仓库"))
        {
            if (retry != null)
            {
                var automatic = retry.AutoRetryEnabled;
                if (ToolboxUi.Toggle("自动重试失败的仓库", ref automatic))
                    retry.ConfigureAutomaticRetry(automatic);
                ToolboxHelp.Inline(MaintenanceHelpTopics.RepoAuto);
                if (ImGui.Button("立即检查并重试"))
                    retry.RequestRetry();
                ToolboxHelp.Inline(MaintenanceHelpTopics.RepoRetry);
                ImGui.TextWrapped(retry.StatusText);
            }
            else
            {
                ImGui.TextWrapped("仓库重试功能未加载，请查看卫月日志。");
            }
        }

        if (ToolboxUi.Header("分队号令栏"))
        {
            if (squadron != null)
            {
                var hide = squadron.Enabled;
                if (ToolboxUi.Toggle("自动隐藏分队号令栏", ref hide))
                    squadron.SetEnabled(hide);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Squadron);
                ImGui.TextWrapped(squadron.SaveError ?? squadron.Status);
            }
            else
            {
                ImGui.TextWrapped("分队号令栏功能未加载，请查看卫月日志。");
            }
        }

        ImGui.TextUnformatted("身位诊断（CSV 记录）");
        ToolboxHelp.Inline(MaintenanceHelpTopics.Positional);
    }
}
