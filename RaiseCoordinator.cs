using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class RaiseCoordinator(IDalamudPluginInterface pi, IPluginLog log, ToolboxPreferences preferences) : IDisposable
{
    private readonly RaiseWrath wrath = new(pi, log);
    private readonly RaiseBossMod boss = new(pi, log);
    private long nextRead, nextBossRead;
    private bool? applied;
    private string? warning;
    private string? saveError;
    private RaiseSetting[] observed = [], bossSettings = [];
    private bool pendingSave;

    internal Configuration Config => preferences.Current;
    internal string WrathStatus => wrath.Status;
    internal string BossStatus => boss.Status;
    internal string? Error => saveError ?? warning;
    internal bool IsAvailable(string key) => observed.Any(x => x.Key == key);

    internal void SetMode(bool? prefer) => Change(c =>
    {
        c.ManageRaiseSwiftcast = prefer.HasValue;
        if (prefer.HasValue) c.ReserveRaiseSwiftcast = !prefer.Value;
    });

    internal void Follow(string key) => Change(c => RaisePolicy.Follow(c, key));

    private void Change(Action<Configuration> edit)
    {
        try
        {
            preferences.Update(edit);
            saveError = null;
            nextRead = nextBossRead = 0;
        }
        catch (Exception error) { saveError = $"未能保存复活选项，沿用原设置。{DiagnosticPrivacy.Error(error)}"; }
    }

    // Read original settings before every policy change, including re-enabling or reloading.
    // The adapters only override the runtime decision, so our own mode switches cannot
    // manufacture external changes and removing an exception never writes into another plugin.
    internal bool Update()
    {
        var now = Environment.TickCount64;
        var prefer = RaisePolicy.Preference(Config);
        if (prefer == applied && (prefer == null || now < nextRead)) return false;
        var requested = nextRead == 0;
        nextRead = now + 1000;
        var modeChanged = applied != prefer;
        var optionsChanged = false;
        string? problem = null;
        var next = new Dictionary<string, RaiseSetting>(Config.RaiseSettings ?? [], StringComparer.Ordinal);
        if (prefer != null)
        {
            var wr = Read("WrathCombo", wrath.Poll);
            if (modeChanged || now >= nextBossRead)
            {
                nextBossRead = now + 2500;
                bossSettings = Read("BossMod", boss.Poll);
            }
            observed = [.. wr, .. bossSettings];
            optionsChanged = RaisePolicy.Observe(next, observed);
            if (optionsChanged || pendingSave || Config.ManageRaiseSwiftcast == null)
            {
                try
                {
                    preferences.Update(c =>
                    {
                        c.ManageRaiseSwiftcast ??= true;
                        c.RaiseSettings = next;
                    });
                    pendingSave = false;
                }
                catch (Exception error)
                {
                    pendingSave = true;
                    problem = $"复活设置未保存，稍后重试。{DiagnosticPrivacy.Error(error)}";
                }
            }
        }
        else observed = bossSettings = [];
        var exceptions = next.Values.Where(x => x.Previous != null).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        try { wrath.Apply(prefer, exceptions); }
        catch (Exception error) { problem = $"WrathCombo 协调失败。{DiagnosticPrivacy.Error(error)}"; }
        try { boss.Apply(prefer, exceptions); }
        catch (Exception error) { problem = $"BossMod 协调失败。{DiagnosticPrivacy.Error(error)}"; }
        if (problem != null && problem != warning)
            log.Warning("[复活管理] {Problem}", problem);
        warning = problem;
        if (modeChanged || requested || optionsChanged && !pendingSave)
            log.Information("[复活管理] 模式 {Mode}，已读取 {Count} 项，外部例外 {Exceptions} 项。{Wrath} {Boss}",
                prefer switch { true => "优先即刻", false => "不主动用即刻", _ => "停用" }, observed.Length, exceptions.Count,
                wrath.Status, boss.Status);
        applied = prefer;
        return requested || modeChanged || optionsChanged;

        RaiseSetting[] Read(string name, Func<RaiseSetting[]> poll)
        {
            try { return poll(); }
            catch (Exception error)
            {
                problem = $"{name} 设置暂时无法读取。{DiagnosticPrivacy.Error(error)}";
                return [];
            }
        }
    }

    public void Dispose()
    {
        try { wrath.Dispose(); }
        finally { boss.Dispose(); }
    }
}
