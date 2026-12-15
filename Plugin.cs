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
    private readonly TargetPriorityModule? targetPriority;
    private readonly WrathTankTargetAdapter? wrathTankTarget;
    private readonly CombatApproach? combatApproach;
    private readonly GlamourOutfitModule? glamourOutfits;
    private readonly CabinetAutoStore? cabinetAutoStore;
    private readonly AutoPotionModule? autoPotion;
    private readonly IdleKeepAlive? idleKeepAlive;
    private readonly SessionShortcuts? session;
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
        IGameConfig gameConfig, IKeyState keys)
    {
        this.commands = commands;
        var preferences = new ToolboxPreferences(LoadPreferences(pi, log), pi.SavePluginConfig);
        daily = new DailyStartup(pi, framework, preferences, log);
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
            sheathedAutomation = new SheathedAutomationModule(daily, pi, preferences, framework, clientState, condition, objects, log,
                () => targetPriority?.HasManualAttackTarget() == true);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 收刀暂停启动失败");
        }
        try
        {
            movementCast = new MovementCastModule(pi, preferences, interop, framework, clientState, condition,
                objects, commands, chat, log, targets, data);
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
                condition, objects, targets, data, chat, log, lifecycle, scanner, () => sheathedAutomation?.IsPaused() == true,
                () => movementCast?.Enabled == true, action => movementCast?.ShouldDelayBossAction(action) == true,
                () => wrathIpcStatus?.Availability ?? WrathIpcAvailability.Unavailable,
                () => wrathTankTarget?.CombatAssistanceEnabled == true,
                (locked, candidates) => wrathTankTarget?.ShouldPauseBossCombat(locked, candidates) == true,
                (action, target, candidates) => wrathTankTarget?.RouteBossCombat(action, target, candidates) ?? target,
                (action, target) => wrathTankTarget?.AllowFinalWrathAttack(action, target) != false);
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 手动目标优先启动失败");
        }
        try
        {
            wrathTankTarget = new WrathTankTargetAdapter(daily, pi, preferences, framework, clientState, condition, objects,
                data, log, () => targetPriority?.HasProtectedTarget() == true, () => sheathedAutomation?.IsPaused() == true,
                targets, () => targetPriority?.ManualCombatLock() ?? 0, () => targetPriority?.HasBorrowedTarget() == true,
                (action, target) => combatApproach?.Request(action, target),
                target => combatApproach?.PreferReachableTarget(target));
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
            monitor = new MonitorModule(pi, interop, objects, targets, data, chat, log, framework, condition)
            {
                ObserveTankDamage = () => wrathTankTarget?.Enabled == true,
                TankDamage = (caster, enemy) => wrathTankTarget?.ObserveDamage(caster, enemy),
            };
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
                installerIcons => MaintenancePanel.DrawMaintenance(retry, iconFix, squadron, installerIcons, idleKeepAlive, session, daily),
                () => MaintenancePanel.DrawCombat(targetPriority, sheathedAutomation, incomingAutoTarget, movementCast, wrathTankTarget,
                    playerUtility, daily),
                () => MaintenancePanel.DrawItems(autoPotion, glamourOutfits, cabinetAutoStore),
                () =>
                {
                    if (translations != null) translations.Draw();
                    else Dalamud.Bindings.ImGui.ImGui.TextWrapped("插件汉化未加载，请查看卫月日志。");
                });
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
        playerUtility?.Dispose();
        idleKeepAlive?.Dispose();
        autoPotion?.Dispose();
        cabinetAutoStore?.Dispose();
        glamourOutfits?.Dispose();
        combatApproach?.Dispose();
        wrathTankTarget?.Dispose();
        targetPriority?.Dispose();
        wrathIpcStatus?.Dispose();
        movementCast?.Dispose();
        sheathedAutomation?.Dispose();
        iconFix?.Dispose();
        squadron?.Dispose();
        retry?.Dispose();
        monitor?.Dispose();
    }
}
