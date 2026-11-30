using Dalamud.Game.Command;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// 原 ResourceLocalization.SquadronHideFeature：分队号令热键栏隐藏管理
internal sealed class SquadronHide : IDisposable
{
    private const string Command = "/squadronhide";
    private readonly ToolboxPreferences preferences;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly OrderHotbar hotbar;
    private readonly bool hasCommand;
    private volatile string? saveError;
    private int disposed;

    internal SquadronHide(ToolboxPreferences preferences, ICommandManager commands,
        IFramework framework, IPluginLog log, IAddonLifecycle lifecycle, IGameGui gameGui, IChatGui chat)
    {
        this.preferences = preferences;
        this.commands = commands;
        this.framework = framework;
        this.log = log;
        this.chat = chat;

        hotbar = new OrderHotbar(lifecycle, gameGui, framework, log, preferences.Current.AutoHideOrderHotbar);

        try
        {
            hotbar.Start();
            hasCommand = commands.AddHandler(Command, new CommandInfo(OnCommand)
            {
                HelpMessage = "管理分队号令热键栏隐藏。支持 on、off、status。",
            });
            if (!hasCommand)
                log.Warning("/squadronhide 已被占用。");
            Refresh();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool Enabled => hotbar.Enabled;
    internal string Status => hotbar.StatusText;
    internal string? SaveError => saveError;

    internal void Refresh() => OnFramework(hotbar.Refresh);

    internal void SetEnabled(bool value, bool announce = false) => OnFramework(() =>
    {
        if (value != Enabled)
        {
            try
            {
                preferences.Update(configuration => configuration.AutoHideOrderHotbar = value);
                hotbar.Enabled = value;
                saveError = null;
            }
            catch (Exception error)
            {
                const string message = "保存分队号令设置失败，请查看卫月日志。";
                saveError = message;
                log.Error(error, message);
                if (announce)
                    chat.PrintError(message);
                return;
            }
        }

        hotbar.Refresh();
        if (announce)
            PrintStatus();
    });

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;

        try
        {
            if (hasCommand)
                commands.RemoveHandler(Command);
        }
        finally
        {
            hotbar.Dispose();
        }
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "":
                Refresh();
                OnFramework(PrintStatus);
                break;
            case "on":
                SetEnabled(true, announce: true);
                break;
            case "off":
                SetEnabled(false, announce: true);
                break;
            case "status":
                OnFramework(() =>
                {
                    hotbar.Refresh();
                    PrintStatus();
                });
                break;
            default:
                OnFramework(() => chat.PrintError($"用法：{Command} [on|off|status]"));
                break;
        }
    }

    private void PrintStatus() =>
        chat.Print($"[分队号令热键栏] 自动隐藏：{(Enabled ? "开启" : "关闭")}。检测状态：{Status}。");

    private void OnFramework(Action action)
    {
        if (Volatile.Read(ref disposed) != 0)
            return;

        _ = framework.RunOnFrameworkThread(() =>
        {
            if (Volatile.Read(ref disposed) != 0)
                return;

            try
            {
                action();
            }
            catch (Exception error)
            {
                log.Error(error, "处理分队号令热键栏时出错。");
            }
        });
    }
}
