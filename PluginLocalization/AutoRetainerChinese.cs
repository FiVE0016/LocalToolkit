using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// AutoRetainer builds many controls once at startup. Translate their labels at the
// verified display sites, never in the original builders, settings, paths or game data.
internal sealed class AutoRetainerChinese(Assembly provider, IPluginLog log) : VerifiedScreenTranslation(
    provider, log, "local.localtoolkit.autoretainer-chinese", Screens, Words.Count,
    typeof(AutoRetainerChinese).GetMethod(nameof(CreatePatch), Callback)!)
{
    private static readonly Dictionary<string, Screen> Screens =
        TranslationResource.Read<Screen[]>("AutoRetainerScreens").ToDictionary(s => s.Hash);
    private static readonly Dictionary<string, string> Words =
        TranslationResource.Read<Dictionary<string, string>>("AutoRetainer");

    // Never resolve an identically named dependency belonging to another plugin,
    // nor patch shared Dalamud, ImGui or default-context methods.
    private Assembly PrivateLibrary(string name)
    {
        var context = AssemblyLoadContext.GetLoadContext(Provider);
        if (context == null || context == AssemblyLoadContext.Default)
            throw new NotSupportedException("AutoRetainer 没有独立的加载环境。");
        var reference = Provider.GetReferencedAssemblies().Single(a => a.Name == name);
        var assembly = context.LoadFromAssemblyName(reference);
        return AssemblyLoadContext.GetLoadContext(assembly) == context && assembly.GetName().Name == name
            ? assembly : throw new NotSupportedException("跳过共享界面库。");
    }

    protected override MethodInfo? Resolve(Screen screen)
    {
        var library = screen.Type switch
        {
            "ECommons.ImGuiMethods.ImGuiEx" when screen.Method == "EzTabBar" => PrivateLibrary("ECommons"),
            var name when name.StartsWith("NightmareUI.OtterGuiWrapper.", StringComparison.Ordinal) => PrivateLibrary("NightmareUI.OtterGuiWrapper"),
            var name when name.StartsWith("NightmareUI.", StringComparison.Ordinal) => PrivateLibrary("NightmareUI"),
            _ => Provider,
        };
        var type = library.GetType(screen.Type);
        if (type == null) return null;
        if (screen.Generic == "BaseType") type = type.BaseType;
        else if (screen.Generic != null)
            type = type.MakeGenericType(PrivateLibrary("AutoRetainerAPI").GetType(screen.Generic, true)!);
        if (type == null || type.Assembly != library) return null;
        var candidates = type.GetMethods(Members).Where(m => m.Name == screen.Method).ToArray();
        return candidates.Length == 1 ? candidates[0] : candidates.SingleOrDefault(m =>
            m.GetMethodBody() != null && PluginCompatibility.Fingerprint(m) == screen.Hash);
    }

    private static string Display(string source)
    {
        if (string.IsNullOrEmpty(source)) return source;
        var split = source.IndexOf("##", StringComparison.Ordinal);
        if (split == 0) return source;
        var visible = split < 0 ? source : source[..split];
        if (!Words.TryGetValue(visible, out var text))
        {
            var key = visible.Trim();
            if (key.Length == 0 || !Words.TryGetValue(key, out var translated)) return source;
            text = visible.Replace(key, translated, StringComparison.Ordinal);
        }
        return split < 0 ? text : text + source[split..];
    }

    private static string Search(string source)
    {
        var translated = Display(source);
        return translated == source ? source : source + "\n" + translated;
    }

    // Only the label supplied to BeginTabItem changes. EzTabBar compares and pushes
    // the original names as IDs for child windows and selected tabs.
    private static string Tab(string source, string bar) =>
        bar == "tabbar" && source is "Retainers" or "Deployables" or "Troubleshooting" or "Statistics" or "About"
            ? Display(source) : source;

    // Match complete messages only in AutoRetainer's troubleshooting, session timer
    // and anomaly views. Inserted character names and values are never retranslated.
    private sealed record Template(string Prefix, Regex Pattern, string Output);
    private static readonly Lazy<Template[]> Templates = new(() => Words
        .Where(p => p.Key.IndexOf("{0}", StringComparison.Ordinal) > 0)
        .OrderByDescending(p => p.Key.Length)
        .Select(p => new Template(p.Key[..p.Key.IndexOf("{0}", StringComparison.Ordinal)],
            new Regex(@"\A" + string.Join("(.+?)", Regex.Split(p.Key, @"\{\d+\}").Select(Regex.Escape)) + @"\z",
                RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(5)), p.Value)).ToArray());

    private static string Message(string source)
    {
        if (string.IsNullOrEmpty(source) || source.Length > 2048) return source;
        if (Words.TryGetValue(source, out var value)) return value;
        foreach (var rule in Templates.Value)
        {
            if (!source.StartsWith(rule.Prefix, StringComparison.Ordinal)) continue;
            try
            {
                var match = rule.Pattern.Match(source);
                if (!match.Success) continue;
                var values = match.Groups.Cast<Group>().Skip(1).Select(g => (object)g.Value).ToArray();
                if (rule.Prefix == "Expert setting \"" || rule.Prefix.StartsWith("Lifestream plugin ", StringComparison.Ordinal))
                    values[0] = Display((string)values[0]);
                return string.Format(CultureInfo.CurrentCulture, rule.Output, values);
            }
            catch (Exception e) when (e is RegexMatchTimeoutException or FormatException) { return source; }
        }
        return source;
    }

    private static class EnumLabels<T> where T : struct, Enum
    {
        internal static readonly Dictionary<T, string> Names = Enum.GetValues<T>().Distinct().ToDictionary(
            value => value, value => Display(value.ToString().Replace('_', ' ')));
    }

    private static IDictionary<T, string> Names<T>(IDictionary<T, string>? original) where T : struct, Enum
    {
        if (original == null) return EnumLabels<T>.Names;
        return typeof(T).Name == "UnlockMode" ? original.ToDictionary(p => p.Key, p => Display(p.Value)) : original;
    }

    private static DynamicMethod CreatePatch(MethodBase original) => BuildPatch(original, Rewrite);

    private static IEnumerable Rewrite(IEnumerable instructions, string hash)
    {
        var screen = Screens[hash];
        var translate = typeof(AutoRetainerChinese).GetMethod(screen.Kind ?? nameof(Display), Callback)!;
        return RewriteScreen(instructions, screen, Display, translate, screen.Kind == nameof(Tab), EnumNames);
    }

    // The last two arguments are optional display names and a value list.
    // Preserve custom names, the by-ref config, filters and original value order.
    private static MethodInfo? EnumNames(MethodInfo combo) =>
        combo is { Name: "EnumCombo", IsGenericMethod: true, DeclaringType.FullName: "ECommons.ImGuiMethods.ImGuiEx" } &&
        combo.GetGenericArguments() is [var mode] && mode.IsEnum && mode.Namespace == "AutoRetainerAPI.Configuration" &&
        combo.GetParameters()[^2].ParameterType == typeof(IDictionary<,>).MakeGenericType(mode, typeof(string))
            ? typeof(AutoRetainerChinese).GetMethod(nameof(Names), Callback)!.MakeGenericMethod(mode) : null;
}
