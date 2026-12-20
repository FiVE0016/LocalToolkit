using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace LocalToolkit;

internal sealed class LazyLootChinese(Assembly provider, IPluginLog log) : VerifiedScreenTranslation(
    provider, log, "local.localtoolkit.lazyloot-chinese", Screens, Words.Count,
    typeof(LazyLootChinese).GetMethod(nameof(CreatePatch), Callback)!)
{
    private static readonly Dictionary<string, Screen> Screens =
        TranslationResource.Read<Screen[]>("LazyLootScreens").ToDictionary(s => s.Hash);
    private static readonly Dictionary<string, string> Words =
        TranslationResource.Read<Dictionary<string, string>>("LazyLoot");

    protected override MethodInfo? Resolve(Screen screen)
    {
        var type = Provider.GetType(screen.Type);
        if (type == null || type.Assembly != Provider) return null;
        var method = type.GetMethod(screen.Method, Members);
        return screen.Generic switch
        {
            null => method,
            nameof(Item) => method?.MakeGenericMethod(typeof(Item)),
            nameof(ContentFinderCondition) => method?.MakeGenericMethod(typeof(ContentFinderCondition)),
            _ => null,
        };
    }

    private static string Display(string value) => Words.GetValueOrDefault(value, value);

    // The spacing menu formats the same enum into a hidden button ID and a caption.
    // Translate the caption and the complete hover hint, never the ID.
    private static string Spacing(string value)
    {
        var prefix = Words["UI spacing: "];
        return value.StartsWith(prefix, StringComparison.Ordinal) ? prefix + Display(value[prefix.Length..]) : value;
    }

    private static DynamicMethod CreatePatch(MethodBase original) => BuildPatch(original, Rewrite);

    private static IEnumerable Rewrite(IEnumerable instructions, string hash)
    {
        var screen = Screens[hash];
        // Only ConfigUi uses dynamic text, for spacing and the rule radio button hints.
        // Result/diagnostic messages are literal substitutions only. No command parsing,
        // gameplay parameters, rule decisions or chat payloads are intercepted.
        if (screen.Text != null && screen.Type != "LazyLoot.ConfigUi")
            throw new InvalidDataException("非界面方法只允许替换提示文字。");
        var translate = typeof(LazyLootChinese).GetMethod(screen.Kind ?? nameof(Display), Callback)!;
        return RewriteScreen(instructions, screen, Display, translate);
    }
}
