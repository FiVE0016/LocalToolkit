using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Only the adapters that install Harmony patches wait here. Never block a framework update
// or a plugin constructor while Dalamud is loading the other plugins in parallel.
internal sealed class DailyStartup : IDisposable
{
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly ToolboxPreferences preferences;
    private readonly IPluginLog log;
    private const string Paused = "已暂停界面汉化和战斗联动。请在「维护」页结束 Daily 安装与更新。";
    private long? started;
    private long? missingSince;
    private long nextCheck;
    private bool seen;
    private bool warned;
    private volatile bool ready;
    private volatile bool disposed;
    private volatile string status = "正在检查 Daily Routines 的启动状态。";

    internal DailyStartup(IDalamudPluginInterface pi, IFramework framework, ToolboxPreferences preferences, IPluginLog log)
    {
        this.pi = pi;
        this.framework = framework;
        this.preferences = preferences;
        this.log = log;
        if (Maintenance)
        {
            status = Paused;
            log.Information("[Daily 兼容] 安装与更新模式，等待手动恢复联动。");
        }
        framework.Update += Update;
    }

    internal bool Ready => ready && !disposed;
    internal string Status => status;
    internal bool Maintenance => preferences.Current.DailyMaintenance;
    internal string? SaveError { get; private set; }

    internal void SetMaintenance(bool value)
    {
        try
        {
            preferences.Update(c => c.DailyMaintenance = value);
            SaveError = null;
        }
        catch (Exception error)
        {
            SaveError = "安装与更新设置未保存，请查看卫月日志。";
            log.Warning(error, "[Daily 兼容] 保存设置失败。");
            return;
        }
        // Applying and then removing a patch does not restore a fresh process.
        // Never claim that toggling this option can undo patches in the current session.
        if (!ready) status = value ? Paused : "正在检查 Daily Routines 的启动状态。";
    }

    private void Update(IFramework sender)
    {
        if (!disposed && !sender.IsFrameworkUnloading) Check(Environment.TickCount64);
    }

    private void Check(long now)
    {
        if (disposed || ready || now < nextCheck) return;
        nextCheck = now + 200;
        if (Maintenance)
        {
            // A long installation must not consume the subsequent loading timeout.
            started = missingSince = null;
            seen = warned = false;
            return;
        }
        started ??= now;
        var elapsed = now - started.Value;
        try
        {
            foreach (var plugin in pi.InstalledPlugins)
            {
                if (!string.Equals(plugin.InternalName, "DailyRoutines", StringComparison.OrdinalIgnoreCase)) continue;
                if (plugin.IsLoaded)
                {
                    Release("卫月已完成 Daily Routines 加载，已允许界面汉化和战斗联动。", elapsed);
                    return;
                }
                if (!seen)
                {
                    seen = true;
                    status = "正在等待 Daily Routines 加载，暂缓界面汉化和战斗联动。";
                    log.Information("[Daily 兼容] {Status}", status);
                }
            }
            // The first few frames can see a partially populated plugin list.
            if (!seen)
            {
                missingSince ??= now;
                if (now - missingSince.Value >= 2_000)
                    Release("未发现 Daily Routines，已允许界面汉化和战斗联动。", elapsed);
            }
        }
        catch (Exception error)
        {
            missingSince = null;
            if (!warned)
            {
                warned = true;
                log.Warning(error, "[Daily 兼容] 暂时无法读取卫月插件列表，将重试。");
            }
        }

        // API 15 does not distinguish a disabled plugin from a pending or failed load.
        if (!ready && elapsed >= 45_000)
            Release("45 秒内未确认 Daily Routines 加载，已恢复联动。若需重新加载 Daily，请使用安装与更新模式。", elapsed);
    }

    private void Release(string message, long elapsed)
    {
        if (disposed || ready) return;
        status = message;
        ready = true;
        framework.Update -= Update;
        log.Information("[Daily 兼容] {Status} 等待 {Elapsed} 毫秒。", message, elapsed);
    }

    public void Dispose()
    {
        disposed = true;
        if (!ready) framework.Update -= Update;
    }
}
