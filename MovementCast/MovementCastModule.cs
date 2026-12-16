using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit.MovementCast;

internal sealed class MovementCastModule : IDisposable
{
    private readonly IDalamudPluginInterface pi;
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly PvpCombatModule? pvp;
    private readonly Func<CastCoordinator> createCoordinator;
    private readonly object sync = new();
    private CastCoordinator? coordinator;
    private long nextCheck;
    private string? problem;
    private volatile bool disposed;

    internal MovementCastModule(IDalamudPluginInterface pi, ToolboxPreferences preferences, IGameInteropProvider interop,
        IFramework framework, IClientState client, ICondition condition, IObjectTable objects, ICommandManager commands,
        IChatGui chat, IPluginLog log, ITargetManager targets, IDataManager data, CliffGuardModule? cliffGuard = null,
        PvpCombatModule? pvp = null, PartySupport? partySupport = null)
    {
        this.pi = pi;
        this.preferences = preferences;
        this.framework = framework;
        this.log = log;
        this.pvp = pvp;
        createCoordinator = () => new(pi, interop, framework, client, condition, objects, commands, chat, log, targets, data,
            () => Enabled, SetEnabled, cliffGuard, pvp, partySupport);
        framework.Update += Update;
    }

    internal bool Enabled => preferences.Current.CoordinateMovementAndCast;
    internal bool SkillGuardReady => coordinator != null && !disposed;

    internal string Status => problem ?? (!Enabled ? "移动与咏唱协调已关闭。" :
        coordinator?.Status ?? "等待自动读条保护就绪。");

    internal void SetEnabled(bool value) => _ = framework.RunOnFrameworkThread(() =>
    {
        try
        {
            if (disposed || value == Enabled) return;
            preferences.Update(config => config.CoordinateMovementAndCast = value);
            log.Information("内置移动与咏唱协调已{State}。", value ? "开启" : "关闭");
            nextCheck = 0;
            Update(framework);
        }
        catch (Exception error)
        {
            problem = "无法保存移动与咏唱协调设置，请查看卫月日志。";
            nextCheck = Environment.TickCount64 + 5_000;
            log.Warning(error, "无法保存移动与咏唱协调设置。");
        }
    });

    internal bool ShouldDelayBossAction(uint actionId) => coordinator?.ShouldDelayBossAction(actionId) == true;

    private void Update(IFramework _)
    {
        lock (sync)
        {
            if (!disposed) Refresh();
        }
    }

    private void Refresh()
    {
        var now = Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 2_000;
        var config = preferences.Current;
        var standalone = pi.InstalledPlugins.Any(plugin => plugin.InternalName == "MovementCastCoordinator" && plugin.IsLoaded);
        var needed = config.CoordinateMovementAndCast || config.ManualTargetPriority || config.PauseAutomationWhenSheathed ||
            (config.CliffGuard && config.CliffGuardDash) || config.PvpTargeting || pvp?.RotationEnabled == true;
        if (!needed || standalone)
        {
            Stop();
            problem = needed && standalone ? "独立版正在运行，内置协调已让出控制。" : null;
            return;
        }
        if (coordinator != null)
        {
            problem = null;
            return;
        }
        try
        {
            coordinator = createCoordinator();
            problem = null;
            log.Information("内置移动与咏唱协调的技能接口已就绪。");
        }
        catch (Exception error)
        {
            const string message = "内置协调暂不可用，请查看卫月日志。";
            if (problem != message) log.Warning(error, "内置移动与咏唱协调启动失败。");
            problem = message;
            nextCheck = now + 10_000;
        }
    }

    private void Stop()
    {
        var current = coordinator;
        coordinator = null;
        current?.Dispose();
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            framework.Update -= Update;
            Stop();
        }
    }
}
