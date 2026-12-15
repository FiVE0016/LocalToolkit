using System.Reflection;
using System.Runtime.Loader;

namespace LocalToolkit;

// Questionable loads the selected language into its own I18N.DotNet instance.
// Missing keys fall back to the original English format string.
internal sealed class QuestionableTranslation : IPluginTranslation
{
    private static readonly Guid I18NModule = new("079e0e47-3e24-4030-af16-404ab6b53298"); // 1.3.1.0
    private readonly Dictionary<string, string> supplements = TranslationResource.Read<Dictionary<string, string>>("Questionable");
    private readonly object localizer;
    private readonly PropertyInfo language;
    private readonly FieldInfo entries;
    private bool disposed;

    public string Status { get; private set; } = "等待 QST 加载语言资源。";

    internal QuestionableTranslation(Assembly plugin)
    {
        var context = AssemblyLoadContext.GetLoadContext(plugin);
        if (plugin.GetName().Name != "Questionable" || context == null || context == AssemblyLoadContext.Default)
            throw new InvalidOperationException("未能确认 QST 的独立语言环境。");
        var i18n = context.Assemblies.SingleOrDefault(a => a.GetName().Name == "I18N.DotNet");
        if (i18n == null || i18n.ManifestModule.ModuleVersionId != I18NModule)
            throw new InvalidOperationException("QST 的语言组件尚未适配。");

        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var global = i18n.GetType("I18N.DotNet.GlobalLocalizer", true)!.GetProperty("Localizer")!.GetValue(null)!;
        localizer = global.GetType().GetField("m_internalLocalizer", fields)!.GetValue(global)
            ?? throw new InvalidOperationException("QST 的语言资源尚未加载。");
        var type = i18n.GetType("I18N.DotNet.ContextLocalizer", true)!;
        language = type.GetProperty("TargetLanguage")!;
        entries = type.GetField("m_localizations", fields)!;
        Refresh();
    }

    public void Refresh()
    {
        if (disposed) return;
        if (!string.Equals((string?)language.GetValue(localizer), "zh-cn", StringComparison.OrdinalIgnoreCase))
        {
            Update(false);
            Status = "在 QST 设置中选择简体中文后生效。";
            return;
        }
        var count = Update(true);
        Status = count == 0 ? "当前词条已有翻译。" : $"已补充 {count} 条简体中文。";
    }

    private int Update(bool enable)
    {
        var current = (Dictionary<string, string>)entries.GetValue(localizer)!;
        Dictionary<string, string>? copy = null;
        var count = 0;
        foreach (var (key, text) in supplements)
        {
            if (!current.TryGetValue(key, out var existing))
            {
                if (!enable) continue;
                (copy ??= new(current, current.Comparer)).Add(key, text);
                count++;
            }
            // A language reload may replace our text with even an identical native translation.
            else if (ReferenceEquals(existing, text))
            {
                if (enable) count++;
                else (copy ??= new(current, current.Comparer)).Remove(key);
            }
        }
        // Publish one snapshot so readers never see a dictionary resize in progress.
        if (copy != null) entries.SetValue(localizer, copy);
        return count;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Update(false);
    }
}
