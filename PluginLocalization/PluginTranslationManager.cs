using System.Reflection;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// An adapter belongs to one loaded plugin assembly. Dispose removes only its own changes.
internal interface IPluginTranslation : IDisposable
{
    string Status { get; }
    IReadOnlyList<string> Unmatched => [];
    bool Pending => false;
    bool TryRecheck() => false;
    void Refresh() { }
}

internal static class TranslationResource
{
    internal static T Read<T>(string id)
    {
        using var stream = typeof(TranslationResource).Assembly.GetManifestResourceStream($"PluginLocalization.{id}.json")
            ?? throw new InvalidDataException(id);
        return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException(id);
    }
}

internal sealed partial class PluginTranslationManager : IDisposable
{
    private enum Kind { Interface, Supplement, Native, Reserved }

    // Without an explicit factory an entry is informational. It never resolves or modifies an assembly.
    private sealed class Entry(string id, string name, Kind kind, Func<Assembly, IPluginTranslation>? attach = null)
    {
        internal readonly string Id = id;
        internal readonly string Name = name;
        internal readonly Kind Category = kind;
        internal readonly Func<Assembly, IPluginTranslation>? Attach = attach;
        internal Assembly? Provider;
        internal IPluginTranslation? Translation;
        internal string? Failure;
        internal long RetryAt;
        internal bool Recheck;
    }

    private readonly DailyStartup daily;
    private readonly IDalamudPluginInterface pi;
    private readonly IPluginLog log;
    private readonly IFramework framework;
    private readonly ToolboxPreferences preferences;
    private readonly Entry[] entries;
    private long nextCheck;
    private bool disposed;

    internal PluginTranslationManager(DailyStartup daily, ToolboxPreferences preferences, IDalamudPluginInterface pi, IFramework framework, IPluginLog log)
    {
        this.daily = daily;
        this.pi = pi;
        this.log = log;
        this.framework = framework;
        this.preferences = preferences;
        entries =
        [
            new("BossMod", "BossMod", Kind.Interface, a => new BossModChinese(a, log)),
            new("WrathCombo", "WrathCombo", Kind.Interface, a => new WrathComboChinese(a, log)),
            new("AutoRetainer", "AutoRetainer", Kind.Interface, a => new AutoRetainerChinese(a, log)),
            new("LazyLoot", "LazyLoot", Kind.Interface, a => new LazyLootChinese(a, log)),
            new("Questionable", "QST / Questionable", Kind.Supplement, a => new QuestionableTranslation(a)),
            new("AutoHook", "AutoHook", Kind.Supplement, a => new ResourceTranslation(a, "zh", log)),
            new("CharacterPanelRefined", "Character Panel Refined", Kind.Supplement, a => new ResourceTranslation(a, "zh", log)),
            new("AutoDuty", "AutoDuty", Kind.Native),
            new("Artisan", "Artisan", Kind.Native),
            new("vnavmesh", "vnavmesh", Kind.Native),
            new("PriceInsight", "Price Insight", Kind.Reserved),
            new("TextAdvance", "TextAdvance", Kind.Reserved),
            new("LootView", "LootView", Kind.Reserved),
            new("CurrencySpender", "CurrencySpender", Kind.Reserved),
            new("Lifestream", "Lifestream", Kind.Reserved),
            new("Automaton", "Automaton / CBT", Kind.Reserved),
            new("DalamudActCompat", "DalamudActCompat", Kind.Reserved),
            new("DailyRoutines", "Daily Routines", Kind.Reserved),
        ];
        framework.Update += Update;
    }

    private bool Enabled(Entry entry) => entry.Attach != null && (entry.Id == "BossMod"
        ? preferences.Current.BossModChinese
        : preferences.Current.DisabledTranslations?.Contains(entry.Id) != true);

    private void SetEnabled(Entry entry, bool enabled)
    {
        if (entry.Attach == null) return;
        preferences.Update(c =>
        {
            if (entry.Id == "BossMod") c.BossModChinese = enabled;
            else if (enabled) c.DisabledTranslations.Remove(entry.Id);
            else c.DisabledTranslations.Add(entry.Id);
        });
        entry.Recheck = true;
        nextCheck = 0;
    }

    private bool Current(Assembly candidate, string id) =>
        pi.GetPlugin(candidate) is { IsLoaded: true } plugin && plugin.InternalName == id;

    private Assembly? FindProvider(Assembly[] assemblies, string id)
    {
        foreach (var assembly in assemblies)
            if (!assembly.IsDynamic && assembly.GetName().Name == id && Current(assembly, id))
                return assembly;
        return null;
    }

    private void Update(IFramework _)
    {
        if (disposed) return;
        var now = Environment.TickCount64;
        var scan = now >= nextCheck;
        if (scan) nextCheck = now + 3_000;
        Assembly[]? assemblies = null;
        foreach (var entry in entries)
        {
            if (entry.Category == Kind.Interface && !daily.Ready) continue;
            if (entry.Attach == null || (!scan && entry.Translation?.Pending != true)) continue;
            try
            {
                if (entry.Recheck)
                {
                    entry.Recheck = false;
                    entry.RetryAt = 0;
                    entry.Failure = null;
                    // A verified adapter may be able to validate its existing patches without reinstalling them.
                    if (!Enabled(entry) || entry.Provider == null || !Current(entry.Provider, entry.Id) ||
                        entry.Translation?.TryRecheck() != true) Detach(entry);
                }
                if (!Enabled(entry)) continue;
                if (entry.Provider != null && !Current(entry.Provider, entry.Id)) Detach(entry);
                if (entry.Translation == null)
                {
                    if (!scan || now < entry.RetryAt) continue;
                    assemblies ??= AppDomain.CurrentDomain.GetAssemblies();
                    var provider = FindProvider(assemblies, entry.Id);
                    if (provider == null) continue;
                    entry.Provider = provider;
                    entry.Translation = entry.Attach(provider);
                    entry.Failure = null;
                    if (entry.Category == Kind.Supplement)
                        log.Information("[插件汉化] {Plugin} {Version} · {Status}", entry.Id, provider.GetName().Version?.ToString() ?? "未知", entry.Translation.Status);
                }
                entry.Translation.Refresh();
            }
            catch (Exception error)
            {
                Detach(entry);
                entry.RetryAt = now + 30_000;
                entry.Failure = "暂时保留原文，可重新检查或查看卫月日志。";
                log.Warning(error, "[插件汉化] {Plugin} 暂时保留原文。", entry.Id);
            }
        }
    }

    private void Detach(Entry entry)
    {
        var translation = entry.Translation;
        entry.Provider = null;
        entry.Translation = null;
        try { translation?.Dispose(); }
        catch (Exception error) { log.Warning(error, "[插件汉化] {Plugin} 恢复原文时出错。", entry.Id); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        framework.Update -= Update;
        foreach (var entry in entries) Detach(entry);
    }
}
