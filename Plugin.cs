using Dalamud.Game.Command;
using Dalamud.Game.Gui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LocalToolkit.MovementCast;
using LocalToolkit.WinMan;

namespace LocalToolkit;

public sealed class Plugin : IDalamudPlugin
{
    private readonly ICommandManager commands;
    private readonly DailyStartup daily;
    private readonly MonitorModule? monitor;
    private readonly RetryModule? retry;
    private readonly SquadronHide? squadron;
    private readonly WindowManagerModule? windowManager;
    private readonly IconFixModule? iconFix;
    private readonly WrathIpcStatus? wrathIpcStatus;
    private readonly WrathPvpMonkFix? pvpMonkFix;
    private readonly PvpCombatModule? pvpCombat;
    private readonly TargetPriorityModule? targetPriority;
    private readonly WrathTankTargetAdapter? wrathTankTarget;
    private readonly CombatApproach? combatApproach;
    private readonly MeleePositionalModule? positionals;
    private readonly JobGaugeLayerModule? jobGauges;
    private readonly QuickPanelLayerModule? quickPanel;
    private readonly AoePositionModule? areaPosition;
    private readonly CliffGuardModule? cliffGuard;
    private readonly GlamourOutfitModule? glamourOutfits;
    private readonly CabinetAutoStore? cabinetAutoStore;
    private readonly MarketPriceModule? marketPrices;
    private readonly AutoPotionModule? autoPotion;
    private readonly AutoGearsetModule? autoGearset;
    private readonly IdleKeepAlive? idleKeepAlive;
    private readonly SessionShortcuts? session;
    private readonly DeveloperModeNotice? developerModeNotice;
    private readonly PluginTranslationManager? translations;
    private readonly PlayerUtilityModule? playerUtility;
    private readonly SheathedAutomationModule? sheathedAutomation;
    private readonly MovementCastModule? movementCast;
    private readonly bool ppmonCommand;
    private readonly bool repoautoCommand;
    private readonly bool iconfixCommand;

    public Plugin(IDalamudPluginInterface pi, IGameInteropProvider interop,
        IObjectTable objects, ITargetManager targets, IDataManager data,
        ICommandManager commands, IChatGui chat, IPluginLog log, IFramework framework,
        IAddonLifecycle lifecycle, IGameGui gameGui, IClientState clientState, ICondition condition, ISigScanner scanner,
        IGameConfig gameConfig, IKeyState keys, IDutyState dutyState, IPartyList party, IJobGauges gauges)
    {
        this.commands = commands;
        var preferences = new ToolboxPreferences(LoadPreferences(pi, log), pi.SavePluginConfig);
        try
        {
            developerModeNotice = new(chat, preferences);
            log.Information("隐藏卫月开发者模式提示 {HideNotice}。", preferences.Current.HideDeveloperModeNotice);
        }
        catch (Exception ex) { log.Warning("开发者模式提示过滤未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        daily = new DailyStartup(pi, framework, preferences, log);
        try { pvpMonkFix = new(daily, pi, preferences, framework, log); }
        catch (Exception error) { log.Warning("[PvP] 武僧连击补丁未加载。{Error}", DiagnosticPrivacy.Error(error)); }
        try { translations = new PluginTranslationManager(daily, preferences, pi, framework, log); }
        catch (Exception error) { log.Warning(error, "插件汉化管理器未加载。"); }
        try
        {
            session = new SessionShortcuts(preferences, pi.Reason, framework, clientState, condition, gameGui, lifecycle, data, keys, log);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 启动与退出功能加载失败，保留游戏默认流程。");
        }
        var incomingAutoTarget = new IncomingAutoTargetModule(gameConfig, framework, clientState, log);
        try
        {
            pvpCombat = new(preferences, daily, pi, framework, clientState, condition, objects, targets, party,
                data, commands, chat, log, dutyState, interop, gameGui, () => movementCast?.SkillGuardReady == true);
        }
        catch (Exception ex) { log.Warning("[PvP] 选敌未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        try
        {
            sheathedAutomation = new SheathedAutomationModule(daily, pi, preferences, framework, clientState, condition, objects, log,
                () => targetPriority?.HasManualAttackTarget() == true);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 收刀暂停启动失败");
        }
        try
        {
            cliffGuard = new(preferences, framework, interop, gameConfig, clientState, condition, objects, log, data,
                () => movementCast?.SkillGuardReady == true);
        }
        catch (Exception ex) { log.Warning("悬崖保护未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        var partySupport = new PartySupport(preferences, framework, clientState, condition, objects, targets, party, data, log,
            () => targetPriority?.SupportLock() ?? 0, () => sheathedAutomation?.IsPaused() == true) { Gauges = gauges };
        try
        {
            movementCast = new MovementCastModule(pi, preferences, interop, framework, clientState, condition,
                objects, commands, chat, log, targets, data, cliffGuard, pvpCombat, partySupport);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 移动与咏唱协调启动失败");
        }
        try
        {
            wrathIpcStatus = new WrathIpcStatus(daily, pi, framework, log);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: Wrath IPC 后台状态检查启动失败");
        }
        try
        {
            targetPriority = new TargetPriorityModule(daily, pi, preferences, interop, commands, framework, clientState,
                condition, objects, targets, data, chat, log, lifecycle, scanner, partySupport, () => sheathedAutomation?.IsPaused() == true,
                () => movementCast?.Enabled == true, action => movementCast?.ShouldDelayBossAction(action) == true,
                () => wrathIpcStatus?.Availability ?? WrathIpcAvailability.Unavailable,
                () => wrathTankTarget?.CombatAssistanceEnabled == true,
                (locked, candidates) => wrathTankTarget?.ShouldPauseBossCombat(locked, candidates) == true,
                (action, target, candidates) => wrathTankTarget?.RouteBossCombat(action, target, candidates) ?? target,
                (action, target) => wrathTankTarget?.AllowFinalWrathAttack(action, target) != false,
                id => wrathTankTarget?.ExcludeEnemy(id) == true);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 手动目标优先启动失败");
        }
        try
        {
            wrathTankTarget = new WrathTankTargetAdapter(daily, pi, preferences, framework, clientState, condition, objects,
                data, log, () => targetPriority?.HasProtectedTarget() == true, () => sheathedAutomation?.IsPaused() == true,
                targets, () => targetPriority?.AttackLock() ?? 0, () => targetPriority?.HasBorrowedTarget() == true,
                (action, target) => combatApproach?.Request(action, target),
                target => combatApproach?.PreferReachableTarget(target)) { PartySupport = partySupport };
            if (targetPriority != null)
            {
                targetPriority.AttackFilter = wrathTankTarget;
                targetPriority.Emergency = wrathTankTarget.Emergency;
            }
            log.Information("[致死保护] 预计单次致死时使用无敌 {Enabled}，无样本单次死刑保底 {Fallback}，含盾体力阈值 {Threshold}%。",
                preferences.Current.LethalInvulnerability, preferences.Current.UnknownTankbusterFallback,
                preferences.Current.UnknownTankbusterThreshold);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 战斗选敌启动失败");
        }
        try
        {
            combatApproach = new CombatApproach(pi, framework, clientState, condition, objects, log,
                () => preferences.Current.ApproachBlockedTarget, () => sheathedAutomation?.CanApproachCombat() == true,
                enemy => wrathTankTarget?.IsInvincible(enemy) == true,
                enemy => wrathTankTarget?.IsSightBlocked(enemy) == true);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 视线受阻时的自动接近功能启动失败");
        }
        try
        {
            if (targetPriority != null && sheathedAutomation != null)
            {
                positionals = new(pi, preferences, daily, framework, clientState, condition, objects, targets, data,
                    log, targetPriority, sheathedAutomation, combatApproach, wrathTankTarget);
                targetPriority.Positionals = positionals;
            }
        }
        catch (Exception ex) { log.Warning("近战身位协调未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        try
        {
            if (targetPriority != null && sheathedAutomation != null && wrathTankTarget != null)
            {
                areaPosition = new(pi, preferences, daily, framework, clientState, condition, objects, targets, data,
                    log, targetPriority, sheathedAutomation, combatApproach, wrathTankTarget);
                targetPriority.AreaPosition = areaPosition;
            }
        }
        catch (Exception ex) { log.Warning("群攻自动站位未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        try { jobGauges = new(preferences, framework, clientState, gameGui, lifecycle, log); }
        catch (Exception ex) { log.Warning("职业量谱置底未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        try { quickPanel = new(preferences, framework, clientState, gameGui, lifecycle, log); }
        catch (Exception ex) { log.Warning("快捷面板置顶未加载。{Error}", DiagnosticPrivacy.Error(ex)); }
        try
        {
            monitor = new MonitorModule(pi, interop, objects, targets, data, chat, log, framework, condition)
            {
                ObserveTankDamage = () => wrathTankTarget?.Enabled == true,
                TankDamage = (caster, enemy) => wrathTankTarget?.ObserveDamage(caster, enemy),
                PvpObserver = pvpCombat,
                AllianceReceipts = partySupport.AllianceReceipts,
                FloorHits = wrathTankTarget?.FloorHits,
                AttackReceipts = targetPriority?.AttackReceipts,
                Emergency = wrathTankTarget?.Emergency,
            };
            if (wrathTankTarget != null) wrathTankTarget.Emergency.ReceiverReady = monitor.ReceivesActionEffects;
            ppmonCommand = commands.AddHandler("/ppmon", new CommandInfo(monitor.OnCommand)
            {
                HelpMessage = "LocalToolkit 身位诊断：on/off/clear/status",
            });
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 身位诊断启动失败");
            monitor?.Dispose();
            monitor = null;
            if (wrathTankTarget != null) wrathTankTarget.Emergency.ReceiverReady = false;
        }

        try
        {
            retry = new RetryModule(chat, log, framework, preferences.Current.AutoRetryRepositories,
                enabled => preferences.Update(configuration => configuration.AutoRetryRepositories = enabled));
            repoautoCommand = commands.AddHandler("/repoauto", new CommandInfo(retry.OnCommand)
            {
                HelpMessage = "LocalToolkit 仓库重试：on/off/now/status",
            });
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 仓库重试启动失败");
            retry?.Dispose();
            retry = null;
        }

        try
        {
            squadron = new SquadronHide(preferences, commands, framework, log, lifecycle, gameGui, chat);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 分队号令热键栏功能启动失败");
            squadron = null;
        }

        try
        {
            iconFix = new IconFixModule(log, framework, preferences.Current.AutoFillPluginIcons,
                enabled => preferences.Update(configuration => configuration.AutoFillPluginIcons = enabled));
            iconfixCommand = commands.AddHandler("/iconfix", new CommandInfo(iconFix.OnCommand)
            {
                HelpMessage = "LocalToolkit 图标补给：on/off/now/status",
            });
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 图标补给功能启动失败");
            iconFix?.Dispose();
            iconFix = null;
        }

        try
        {
            glamourOutfits = new GlamourOutfitModule(preferences, framework, gameGui, clientState, data, log,
                message => chat.Print(message));
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 投影柜自动收纳启动失败");
        }

        try
        {
            cabinetAutoStore = new CabinetAutoStore(preferences, framework, gameGui, clientState, data, log,
                message => chat.Print(message));
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 收藏柜自动收藏启动失败");
        }

        try
        {
            marketPrices = new MarketPriceModule(preferences, pi, gameGui, data, clientState, log);
        }
        catch (Exception ex)
        {
            log.Warning("[国服比价] 初始化失败。{Error}", DiagnosticPrivacy.Error(ex));
        }

        try
        {
            autoGearset = new AutoGearsetModule(preferences, framework, clientState, condition, objects, log, interop, data, gameGui);
        }
        catch (Exception ex)
        {
            log.Warning("[套装更新] 初始化失败。{Error}", DiagnosticPrivacy.Error(ex));
        }

        try
        {
            autoPotion = new AutoPotionModule(preferences, framework, clientState, condition, objects, data, log);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 自动喝药启动失败");
        }

        try
        {
            idleKeepAlive = new IdleKeepAlive(preferences, framework, clientState, log);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 防挂机登出启动失败");
        }
        try
        {
            playerUtility = new PlayerUtilityModule(preferences, framework, clientState, condition, objects, log);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 盾姿与冲刺启动失败");
        }
        try
        {
            windowManager = new WindowManagerModule(pi, commands, log, framework, clientState, condition, interop,
                new DutyGuideTitle(clientState, dutyState, data),
                installerIcons => MaintenancePanel.DrawMaintenance(retry, iconFix, squadron, installerIcons,
                    idleKeepAlive, session, daily, developerModeNotice),
                () => MaintenancePanel.DrawCombat(targetPriority, sheathedAutomation, incomingAutoTarget, movementCast, wrathTankTarget,
                    playerUtility, daily, positionals, jobGauges, cliffGuard, quickPanel, areaPosition),
                () => MaintenancePanel.DrawItems(autoPotion, glamourOutfits, cabinetAutoStore, preferences, autoGearset, marketPrices),
                () =>
                {
                    if (translations != null) translations.Draw();
                    else Dalamud.Bindings.ImGui.ImGui.TextWrapped("插件汉化未加载，请查看卫月日志。");
                },
                drawPvp: () => MaintenancePanel.DrawPvp(pvpMonkFix, pvpCombat),
                preferences: preferences, combat: pvpCombat);
            log.Information("[插件速启] 已接入卫月主界面与设置入口，显示插件名称 {Names}。", preferences.Current.LauncherShowNames);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 窗口管理功能启动失败");
            windowManager = null;
        }

        log.Information("LocalToolkit {Version} 已加载。", typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "未知");
    }

    private static Configuration? LoadPreferences(IDalamudPluginInterface pi, IPluginLog log)
    {
        try
        {
            return pi.GetPluginConfig() as Configuration;
        }
        catch (Exception error)
        {
            log.Warning(error, "LocalToolkit: 读取工具箱设置失败，使用默认值。");
            return null;
        }
    }

    public void Dispose()
    {
        developerModeNotice?.Dispose();
        daily.Dispose();
        translations?.Dispose();
        session?.Dispose();
        if (ppmonCommand)
            commands.RemoveHandler("/ppmon");
        if (repoautoCommand)
            commands.RemoveHandler("/repoauto");
        if (iconfixCommand)
            commands.RemoveHandler("/iconfix");
        windowManager?.Dispose();
        pvpCombat?.Dispose();
        pvpMonkFix?.Dispose();
        quickPanel?.Dispose();
        jobGauges?.Dispose();
        playerUtility?.Dispose();
        idleKeepAlive?.Dispose();
        marketPrices?.Dispose();
        autoGearset?.Dispose();
        autoPotion?.Dispose();
        cabinetAutoStore?.Dispose();
        glamourOutfits?.Dispose();
        combatApproach?.Dispose();
        wrathTankTarget?.Dispose();
        targetPriority?.Dispose();
        wrathIpcStatus?.Dispose();
        movementCast?.Dispose();
        cliffGuard?.Dispose();
        sheathedAutomation?.Dispose();
        iconFix?.Dispose();
        squadron?.Dispose();
        retry?.Dispose();
        monitor?.Dispose();
    }
}
