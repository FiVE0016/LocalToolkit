using Dalamud.Bindings.ImGui;
using LocalToolkit.MovementCast;
using LocalToolkit.WinMan;

namespace LocalToolkit;

internal static class MaintenancePanel
{
    internal static void DrawCombat(TargetPriorityModule? targetPriority, SheathedAutomationModule? sheathedAutomation,
        IncomingAutoTargetModule incomingAutoTarget, MovementCastModule? movementCast, WrathTankTargetAdapter? wrathTankTarget,
        PlayerUtilityModule? playerUtility)
    {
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
                }
                if (ImGui.Button("锁定当前目标"))
                    targetPriority.LockCurrent();
                ImGui.SameLine();
                if (ImGui.Button("解除锁定"))
                    targetPriority.ReleaseCurrent();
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
            var sprint = playerUtility.AutoSprint;
            if (ImGui.Checkbox("PvE 冲刺可用时自动使用", ref sprint))
                playerUtility.SetAutoSprint(sprint);
            var sheathedOnly = playerUtility.SprintOnlyWhenSheathed;
            ImGui.BeginDisabled(!sprint);
            if (ImGui.Checkbox("仅在收刀状态下自动冲刺", ref sheathedOnly))
                playerUtility.SetSprintOnlyWhenSheathed(sheathedOnly);
            ImGui.EndDisabled();
        }

        if (ImGui.CollapsingHeader("辅助无敌"))
        {
            if (targetPriority != null)
            {
                var reserve = targetPriority.ReserveTankInvulnerability;
                if (ImGui.Checkbox("把四坦无敌留给手动施放", ref reserve))
                    targetPriority.SetReserveTankInvulnerability(reserve);
                ImGui.TextWrapped("适用于已适配的 WrathCombo 和 BossMod 自动循环。自动救命需要结算前可确认的致死伤害数据。");
                if (reserve)
                {
                    var wrathStatus = wrathTankTarget?.TankInvulnerabilityProtectionReady == true ? "已接入" : "未接入";
                    var bossStatus = targetPriority.TankInvulnerabilityBossReady ? "已接入" : "未接入";
                    ImGui.TextUnformatted($"WrathCombo {wrathStatus} · BossMod {bossStatus}");
                }
            }
            else
            {
                ImGui.TextWrapped("辅助无敌未加载，请查看卫月日志。");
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
        ImGui.TextWrapped("WrathCombo 自动循环只统计可攻击且非无敌的敌人。坦克还需确认两只怪的仇恨都在自己身上。");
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
                var dutyOnly = autoPotion.DutyOnly;
                if (ImGui.Checkbox("仅限副本内自动喝药", ref dutyOnly))
                    autoPotion.SetDutyOnly(dutyOnly);
                ImGui.TextWrapped($"优先用能回满的最小剂量，无药能回满时用当前回血最多的。至少利用 {AutoPotionPlanner.MinimumUsefulPercent}% 药效，同等回血优先普通品质。");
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
                ImGui.TextWrapped("只把无法放进收藏柜的装备收纳成投影套装，包括补齐已有套装。每件收纳消耗一个幻象棱晶。");
                ImGui.TextWrapped("已在投影柜里、能放进收藏柜的装备会自动取出，包括套装中的可收藏部件。");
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
                var includeModified = cabinet.IncludeModified;
                ImGui.BeginDisabled(!enabled);
                if (ImGui.Checkbox("也收藏会清除装备附加状态的物品", ref includeModified))
                    cabinet.SetIncludeModified(includeModified);
                ImGui.EndDisabled();
                ImGui.TextWrapped("收藏会清除染色、投影、魔晶石、队徽和精炼度。会跳过职业装备套装中登记的装备。");
                ImGui.TextWrapped(cabinet.Status);
            }
            else
            {
                ImGui.TextWrapped("收藏柜功能未加载，请查看卫月日志。");
            }
        }

    }

    internal static void DrawMaintenance(RetryModule? retry, IconFixModule? icons, SquadronHide? squadron,
        InstallerIconRepair installerIcons, IdleKeepAlive? idle, SessionShortcuts? session, BossModChinese? bossChinese)
    {
        if (bossChinese != null && ImGui.CollapsingHeader("BossMod 中文界面"))
        {
            var enabled = bossChinese.Enabled;
            if (ImGui.Checkbox("汉化 BossMod 的设置和常用界面", ref enabled))
                bossChinese.SetEnabled(enabled);
            ImGui.TextWrapped(bossChinese.Status);
            ImGui.TextWrapped("仅替换显示文字，预设名称、命令和配置保持原样。未收录的文字显示原文。");
        }

        if (ImGui.CollapsingHeader("启动与退出"))
        {
            if (session != null)
            {
                var skipIntro = session.SkipIntro;
                if (ImGui.Checkbox("启动时跳过开屏并进入选角界面", ref skipIntro))
                    session.SetSkipIntro(skipIntro);
                ImGui.TextWrapped("仅在游戏启动时操作一次，保留选角和登录提示。按住 Shift 可临时跳过自动操作。");
                var skipCountdown = session.SkipCountdown;
                if (ImGui.Checkbox("确认退出游戏后跳过 20 秒倒计时", ref skipCountdown))
                    session.SetSkipCountdown(skipCountdown);
                ImGui.TextWrapped("保留退出确认。返回标题画面、战斗中、副本内和排队时沿用原流程。");
                ImGui.TextWrapped(session.Status);
            }
            else
                ImGui.TextWrapped("启动与退出功能未加载，请查看卫月日志。");
        }

        if (idle != null && ImGui.CollapsingHeader("防挂机登出"))
        {
            var enabled = idle.Enabled;
            if (ImGui.Checkbox("长时间无输入时重置游戏闲置计时", ref enabled))
                idle.SetEnabled(enabled);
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
