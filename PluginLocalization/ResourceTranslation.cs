using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Only replace the generated accessor's own ResourceManager. Each pair is [reviewed fallback, zh-CN].
internal sealed class ResourceTranslation : IPluginTranslation
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
    private readonly List<(FieldInfo Field, Overlay Replacement)> installed = [];
    private readonly List<string> skipped = [];
    private readonly IPluginLog log;
    private readonly Assembly plugin;
    private readonly Func<CultureInfo?> culture;
    private readonly int count;
    private readonly int native;

    public IReadOnlyList<string> Unmatched => skipped;
    public string Status { get; private set; } = "";

    internal ResourceTranslation(Assembly plugin, string locale, IPluginLog log)
    {
        this.plugin = plugin;
        this.log = log;
        var id = plugin.GetName().Name!;
        var data = TranslationResource.Read<Dictionary<string, Dictionary<string, string[]>>>(id);
        var zh = CultureInfo.GetCultureInfo(locale);
        // Wrath's preset and a few job resource classes leave Culture unset. Follow the
        // auto-rotation UI for these calls, including after a language switch.
        var anchor = id == "WrathCombo" ? WrathComboChinese.LanguageSource : data.Keys.First();
        var getter = plugin.GetType(anchor, true)!.GetProperty("Culture", Static)!.GetMethod!.CreateDelegate<Func<CultureInfo?>>();
        var fallback = id == "WrathCombo" ? WrathComboChinese.LanguageField(plugin) : null;
        culture = fallback == null ? getter : () => getter() ?? (CultureInfo?)fallback.GetValue(null);
        try
        {
            foreach (var (group, pairs) in data)
            {
                var type = plugin.GetType(group);
                var field = type?.GetField("resourceMan", Static);
                if (field == null || field.IsInitOnly || field.FieldType != typeof(ResourceManager) ||
                    type!.GetProperty("ResourceManager", Static)?.GetValue(null) is not ResourceManager manager ||
                    manager.GetType() != typeof(ResourceManager) || manager.BaseName != group ||
                    !ReferenceEquals(field.GetValue(null), manager))
                {
                    skipped.AddRange(pairs.Keys.Select(key => group + "." + key));
                    continue;
                }
                var applicable = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (var (key, pair) in pairs)
                {
                    if (pair.Length != 2 || string.IsNullOrWhiteSpace(pair[1]) ||
                        manager.GetString(key, CultureInfo.InvariantCulture) != pair[0])
                    {
                        skipped.Add(group + "." + key);
                        continue;
                    }
                    var text = manager.GetString(key, zh);
                    if (!string.IsNullOrWhiteSpace(text) && text != pair[0]) { ++native; continue; }
                    applicable.Add(key, pair);
                }
                if (applicable.Count == 0) continue;
                var overlay = new Overlay(manager, plugin, applicable, culture, id == "WrathCombo");
                installed.Add((field, overlay));
                field.SetValue(null, overlay);
                count += applicable.Count;
            }
            Refresh();
            InvalidateDisplayCache();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Refresh()
    {
        Status = UsingChinese
            ? $"已补充 {count} 条" + (native > 0 ? $"，原插件已补 {native} 条" : "")
            : "在插件中选择简体中文后生效";
        if (skipped.Count > 0) Status += $"，跳过 {skipped.Count} 条";
    }

    internal bool UsingChinese => IsSimplified(culture() ?? CultureInfo.CurrentUICulture);

    internal bool VerifyResources()
    {
        if (skipped.Count != 0 || installed.Count == 0 ||
            installed.Any(p => !ReferenceEquals(p.Field.GetValue(null), p.Replacement))) return false;
        InvalidateDisplayCache();
        Refresh();
        return true;
    }

    internal static bool IsSimplified(CultureInfo language) =>
        language.Name is "zh" or "zh-CN" or "zh-Hans" or "zh-SG" or "zh-Hans-CN" or "zh-Hans-SG";

    private sealed class Overlay(ResourceManager original, Assembly assembly, Dictionary<string, string[]> pairs,
        Func<CultureInfo?> getCulture, bool followWrath) : ResourceManager(original.BaseName, assembly)
    {
        internal ResourceManager Original => original;
        internal volatile bool Active = true;

        public override string? GetString(string name) => GetString(name, null);
        public override string? GetString(string name, CultureInfo? culture)
        {
            // Some Wrath resource groups never receive OnLanguageChanged. Ask for their native
            // Chinese translations before falling back, even on an English framework thread.
            if (Active && followWrath && culture == null && getCulture() is { } ui && IsSimplified(ui))
                culture = ui;
            var current = original.GetString(name, culture);
            if (Active && pairs.TryGetValue(name, out var pair) &&
                (current == pair[0] || string.IsNullOrWhiteSpace(current)) &&
                IsSimplified(culture ?? getCulture() ?? CultureInfo.CurrentUICulture)) return pair[1];
            return current;
        }
    }

    private void InvalidateDisplayCache()
    {
        if (installed.Count == 0 || plugin.GetName().Name != "WrathCombo" ||
            plugin.ManifestModule.ModuleVersionId != new Guid("484f5386-49db-45ed-99d9-5f49b28999f9")) return;
        try
        {
            // Clear only the localized display caches used by Text.OnLanguageChanged.
            // Calling the SettingsList getter would build settings before the user opens that page.
            foreach (var name in new[] { "PresetLocalization", "Misc" })
                plugin.GetType("WrathCombo.Window.Text+" + name, true)!.GetMethod("Clear", Static)!.Invoke(null, null);
            var settings = plugin.GetType("WrathCombo.Window.Tabs.Settings", true)!;
            (settings.GetField("<SettingsList>k__BackingField", Static)?.GetValue(null) as IList)?.Clear();
            var setting = plugin.GetType("WrathCombo.Window.Functions.Setting", true)!;
            (setting.GetField("CachedSettings", Static)?.GetValue(null) as IDictionary)?.Clear();
        }
        catch (Exception e) { log.Warning(e, "[插件汉化] WrathCombo 的部分文字将在重新加载后刷新。"); }
    }

    public void Dispose()
    {
        foreach (var (field, overlay) in installed)
        {
            overlay.Active = false;
            try
            {
                if (ReferenceEquals(field.GetValue(null), overlay)) field.SetValue(null, overlay.Original);
            }
            catch (Exception e) { log.Warning(e, "[插件汉化] 无法还原 {Group} 的原始语言资源。", overlay.BaseName); }
        }
        InvalidateDisplayCache();
        installed.Clear();
    }
}
