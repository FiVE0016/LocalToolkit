using Dalamud.Bindings.ImGui;
using LocalToolkit.MovementCast;
using LocalToolkit.WinMan;

namespace LocalToolkit;

internal static class MaintenancePanel
{
    internal static void DrawCombat(TargetPriorityModule? targetPriority, SheathedAutomationModule? sheathedAutomation,
        IncomingAutoTargetModule incomingAutoTarget, MovementCastModule? movementCast, WrathTankTargetAdapter? wrathTankTarget,
        PlayerUtilityModule? playerUtility, DailyStartup daily)
    {
        if (!daily.Ready) ImGui.TextWrapped(daily.Status);
        if (ImGui.CollapsingHeader("受击选敌"))
        {
            var available = incomingAutoTarget.TryGetEnabled(out var enabled);
            ImGui.BeginDisabled(!available);
            if (ImGui.Checkbox("受击时自动选中攻击者", ref enabled)) incomingAutoTarget.SetEnabled(enabled);
            ImGui.EndDisabled();
            ToolboxHelp.Inline(ToolboxHelp.IncomingAutoTarget);
            if (incomingAutoTarget.Status is { } error) ImGui.TextWrapped(error);
            else if (!available) ImGui.TextWrapped("进入角色后可修改游戏设置。");
        }

        if (ImGui.CollapsingHeader("移动与咏唱协调"))
        {
            if (movementCast != null)
            {
                var enabled = movementCast.Enabled;
                if (ImGui.Checkbox("移动或躲避时推迟自动读条", ref enabled)) movementCast.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.MovementCast);
                ImGui.TextWrapped(movementCast.Status);
            }
            else
            {
                ImGui.TextWrapped("移动与咏唱协调未加载，请查看卫月日志。");
                ToolboxHelp.Inline(ToolboxHelp.MovementCast);
            }
        }

        if (ImGui.CollapsingHeader("收刀暂停"))
        {
            if (sheathedAutomation != null)
            {
                var enabled = sheathedAutomation.Enabled;
                if (ImGui.Checkbox("收刀时暂停自动操作", ref enabled)) sheathedAutomation.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.SheathedAutomation);
                ImGui.TextWrapped(sheathedAutomation.Status);
            }
            else
            {
                ImGui.TextWrapped("收刀暂停未加载，请查看卫月日志。");
                ToolboxHelp.Inline(ToolboxHelp.SheathedAutomation);
            }
        }

        if (ImGui.CollapsingHeader("手动目标优先"))
        {
            if (targetPriority != null)
            {
                var enabled = targetPriority.Enabled;
                if (ImGui.Checkbox("启用手动目标优先", ref enabled))
                    targetPriority.SetEnabled(enabled);
                ToolboxHelp.Inline(ToolboxHelp.TargetPriority);
                var unlockOnDeath = targetPriority.UnlockOnTargetDeath;
                if (ImGui.Checkbox("目标死亡后自动解除锁定", ref unlockOnDeath))
                    targetPriority.SetUnlockOnTargetDeath(unlockOnDeath);
                ToolboxHelp.Inline(ToolboxHelp.TargetDeathRelease);
                if (wrathTankTarget != null)
                {
                    var singleTarget = wrathTankTarget.ManualSingleTargetOnly;
                    if (ImGui.Checkbox("让 WrathCombo 对锁定目标使用单体循环", ref singleTarget))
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

        if (ImGui.CollapsingHeader("坦克仇恨与移动选敌"))
        {
            if (wrathTankTarget != null)
            {
                var enabled = wrathTankTarget.Enabled;
                if (ImGui.Checkbox("盾姿开启时优先补仇恨", ref enabled))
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

        if (playerUtility != null && ImGui.CollapsingHeader("盾姿与冲刺"))
        {
            var enterDuty = playerUtility.AutoTankStance;
            if (ImGui.Checkbox("坦克进入 PvE 副本时自动开盾姿", ref enterDuty))
                playerUtility.SetAutoTankStance(enterDuty);
            ToolboxHelp.Inline(ToolboxHelp.TankStance);
            var sprint = playerUtility.AutoSprint;
            if (ImGui.Checkbox("PvE 冲刺可用时自动使用", ref sprint))
                playerUtility.SetAutoSprint(sprint);
            ToolboxHelp.Inline(ToolboxHelp.Sprint);
            var sheathedOnly = playerUtility.SprintOnlyWhenSheathed;
            ImGui.BeginDisabled(!sprint);
            if (ImGui.Checkbox("仅在收刀状态下自动冲刺", ref sheathedOnly))
                playerUtility.SetSprintOnlyWhenSheathed(sheathedOnly);
            ImGui.EndDisabled();
            ToolboxHelp.Inline(ToolboxHelp.SheathedSprint);
        }

        if (ImGui.CollapsingHeader("保留坦克无敌"))
        {
            if (targetPriority != null)
            {
                var reserve = targetPriority.ReserveTankInvulnerability;
                if (ImGui.Checkbox("把四坦无敌留给手动施放", ref reserve))
                    targetPriority.SetReserveTankInvulnerability(reserve);
                ToolboxHelp.Inline(ToolboxHelp.ReserveInvulnerability);
                ImGui.TextWrapped("只拦截下方已接入的自动循环。工具箱不会预测致死伤害或自动开无敌，请自行判断施放时机。");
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

        if (ImGui.CollapsingHeader("战斗目标"))
        {
            if (wrathTankTarget != null)
            {
                var invincible = wrathTankTarget.InvincibleEnabled;
                if (ImGui.Checkbox("处理无敌目标", ref invincible))
                    wrathTankTarget.SetInvincible(invincible);
                ToolboxHelp.Inline(ToolboxHelp.InvincibleTarget);
                var approach = wrathTankTarget.ApproachEnabled;
                if (ImGui.Checkbox("视线受阻时自动接近", ref approach))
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
        CabinetAutoStore? cabinetAutoStore)
    {
        if (ImGui.CollapsingHeader("自动喝药"))
        {
            if (autoPotion is { Available: true })
            {
                var enabled = autoPotion.Enabled;
                if (ImGui.Checkbox("缺血时自动使用恢复药", ref enabled))
                    autoPotion.SetEnabled(enabled);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Potions);
                var dutyOnly = autoPotion.DutyOnly;
                if (ImGui.Checkbox("仅限副本内自动喝药", ref dutyOnly))
                    autoPotion.SetDutyOnly(dutyOnly);
                ToolboxHelp.Inline(MaintenanceHelpTopics.PotionDutyOnly);
                ImGui.TextWrapped($"缺少的 HP 达到单瓶预计回复量的 {AutoPotionPlanner.MinimumUsefulPercent}% 才考虑这瓶药。优先选能回满且溢出最少的药，否则选回复量最大的药。脱战后也可能使用。");
            }
            else
            {
                ImGui.TextWrapped("自动喝药不可用，请查看卫月日志。");
            }
        }

        if (ImGui.CollapsingHeader("投影柜"))
        {
            if (glamourOutfits is { } outfits)
            {
                var enabled = outfits.Enabled;
                if (ImGui.Checkbox("打开投影柜时自动整理", ref enabled))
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

        if (ImGui.CollapsingHeader("收藏柜"))
        {
            if (cabinetAutoStore is { } cabinet)
            {
                var enabled = cabinet.Enabled;
                if (ImGui.Checkbox("打开收藏柜时自动收藏", ref enabled))
                    cabinet.SetEnabled(enabled);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Cabinet);
                var includeModified = cabinet.IncludeModified;
                ImGui.BeginDisabled(!enabled);
                if (ImGui.Checkbox("也收藏会清除装备附加状态的物品", ref includeModified))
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
        InstallerIconRepair installerIcons, IdleKeepAlive? idle, SessionShortcuts? session, DailyStartup daily)
    {
        if (ImGui.CollapsingHeader("Daily Routines 兼容", daily.Maintenance
                ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
        {
            ImGui.TextWrapped(daily.Status);
            var maintenance = daily.Maintenance;
            if (ImGui.Checkbox("安装与更新模式", ref maintenance)) daily.SetMaintenance(maintenance);
            ToolboxHelp.Inline(MaintenanceHelpTopics.DailyCompatibility);
            if (daily.Maintenance && daily.Ready)
                ImGui.TextWrapped("请完整退出并重启游戏。当前进程已经允许联动，单独重载工具箱无法清除影响。");
            else if (daily.Maintenance)
                ImGui.TextWrapped("确认 Daily 模块列表正常后，取消勾选即可恢复界面汉化和战斗联动。");
            else
                ImGui.TextWrapped("正常启动无需勾选。要安装、更新或重新启用 Daily，请先勾选并重启游戏，完成后取消勾选。");
            if (daily.SaveError != null) ImGui.TextWrapped(daily.SaveError);
        }

        if (ImGui.CollapsingHeader("启动与退出"))
        {
            if (session != null)
            {
                var skipIntro = session.SkipIntro;
                if (ImGui.Checkbox("启动时尝试跳过开屏并点击「开始」", ref skipIntro))
                    session.SetSkipIntro(skipIntro);
                ToolboxHelp.Inline(MaintenanceHelpTopics.Session);
                ImGui.TextWrapped("仅在游戏启动时操作一次，保留选角和登录提示。按住 Shift 可临时跳过自动操作。");
                var skipCountdown = session.SkipCountdown;
                if (ImGui.Checkbox("确认退出游戏后尝试跳过倒计时", ref skipCountdown))
                    session.SetSkipCountdown(skipCountdown);
                ToolboxHelp.Inline(MaintenanceHelpTopics.ExitCountdown);
                ImGui.TextWrapped("保留退出确认。返回标题画面、战斗中、副本内和排队时沿用原流程。");
                ImGui.TextWrapped(session.Status);
            }
            else
                ImGui.TextWrapped("启动与退出功能未加载，请查看卫月日志。");
        }

        if (idle != null && ImGui.CollapsingHeader("防挂机登出"))
        {
            var enabled = idle.Enabled;
            if (ImGui.Checkbox("闲置时向游戏窗口短按左 Ctrl", ref enabled))
                idle.SetEnabled(enabled);
            ToolboxHelp.Inline(MaintenanceHelpTopics.Idle);
            ImGui.TextWrapped("尝试减少闲置登出。模拟按键可能影响同时按下的快捷键。");
        }

        if (ImGui.CollapsingHeader("插件图标"))
        {
            if (icons != null)
            {
                var automatic = icons.AutoEnabled;
                if (ImGui.Checkbox("自动补齐缺失图标", ref automatic))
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

        if (ImGui.CollapsingHeader("插件仓库"))
        {
            if (retry != null)
            {
                var automatic = retry.AutoRetryEnabled;
                if (ImGui.Checkbox("自动重试失败的仓库", ref automatic))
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

        if (ImGui.CollapsingHeader("分队号令栏"))
        {
            if (squadron != null)
            {
                var hide = squadron.Enabled;
                if (ImGui.Checkbox("自动隐藏分队号令栏", ref hide))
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
