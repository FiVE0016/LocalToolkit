using Dalamud.Game.Command;
using Dalamud.Game.Gui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LocalToolkit.WinMan;

namespace LocalToolkit;

public sealed class Plugin : IDalamudPlugin
{
    private readonly ICommandManager commands;
    private readonly MonitorModule? monitor;
    private readonly RetryModule? retry;
    private readonly SquadronHide? squadron;
    private readonly WindowManagerModule? windowManager;
    private readonly IconFixModule? iconFix;
    private readonly bool ppmonCommand;
    private readonly bool repoautoCommand;
    private readonly bool iconfixCommand;

    public Plugin(IDalamudPluginInterface pi, IGameInteropProvider interop,
        IObjectTable objects, ITargetManager targets, IDataManager data,
        ICommandManager commands, IChatGui chat, IPluginLog log, IFramework framework,
        IAddonLifecycle lifecycle, IGameGui gameGui, IClientState clientState, ICondition condition)
    {
        this.commands = commands;
        var preferences = new ToolboxPreferences(LoadPreferences(pi, log), pi.SavePluginConfig);
        try
        {
            monitor = new MonitorModule(pi, interop, objects, targets, data, chat, log, framework, condition);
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
            windowManager = new WindowManagerModule(pi, commands, log, framework, clientState,
                installerIcons => MaintenancePanel.Draw(retry, iconFix, squadron, installerIcons));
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
        if (ppmonCommand)
            commands.RemoveHandler("/ppmon");
        if (repoautoCommand)
            commands.RemoveHandler("/repoauto");
        if (iconfixCommand)
            commands.RemoveHandler("/iconfix");
        windowManager?.Dispose();
        iconFix?.Dispose();
        squadron?.Dispose();
        retry?.Dispose();
        monitor?.Dispose();
    }
}
