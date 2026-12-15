using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Resources;
using System.Runtime.Loader;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Flags = System.Reflection.BindingFlags;

// UserConfig initializes its label width through ImGui. Supply only an in-memory test context.
internal sealed unsafe class TestGui : IDisposable
{
    private readonly ImGuiContextPtr context = ImGui.CreateContext();
    internal TestGui()
    {
        ImGui.SetCurrentContext(context);
        var io = ImGui.GetIO();
        io.IniFilename = null;
        io.DisplaySize = new(1920, 1080);
        io.DeltaTime = 1f / 60;
        io.Fonts.AddFontDefault();
        io.Fonts.Build();
        ImGui.NewFrame();
    }
    public void Dispose()
    {
        ImGui.EndFrame();
        ImGui.DestroyContext(context);
    }
}

internal sealed class WrathUiTests
{
    private const Flags Static = Flags.Static | Flags.NonPublic | Flags.Public;
    private readonly Assembly plugin;
    private readonly Type adapter;
    private readonly MethodInfo change;
    private readonly MethodInfo target;
    private readonly PropertyInfo islandCulture;
    private readonly PropertyInfo islandLabel;
    private readonly string nativeChinese;
    private readonly string nativeEnglish;
    private readonly Dictionary<string, string> display;
    private bool inspected;
    private string language = "zh";
    private Type Wrath(string type) => plugin.GetType("WrathCombo." + type, true)!;
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal WrathUiTests(Assembly plugin, Assembly kit, object log)
    {
        this.plugin = plugin;
        adapter = kit.GetType("LocalToolkit.WrathComboChinese", true)!;
        using var file = kit.GetManifestResourceStream("PluginLocalization.WrathComboDisplay.json")!;
        display = JsonSerializer.Deserialize<Dictionary<string, string>>(file)!;
        var context = AssemblyLoadContext.GetLoadContext(plugin)!;
        var commons = context.LoadFromAssemblyName(plugin.GetReferencedAssemblies().Single(n => n.Name == "ECommons"));
        var svc = commons.GetType("ECommons.DalamudServices.Svc", true)!;
        foreach (var name in new[] { "PluginInterface", "ClientState" })
        {
            var prop = svc.GetProperty(name, Static)!;
            var proxy = DispatchProxy.Create(prop.PropertyType, typeof(Stub));
            ((Stub)proxy).Call = (m, _) => m.Name switch
            {
                "get_UiLanguage" => language,
                "get_ClientLanguage" => Enum.ToObject(m.ReturnType, 4),
                _ => null
            };
            prop.SetValue(null, proxy);
        }
        svc.GetProperty("Log", Static)!.SetValue(null, log);
        change = Wrath("Window.Text").GetMethod("OnLanguageChanged", Static)!;
        target = Wrath("Window.Functions.UserConfig").GetMethod("TargetDisplayNameFromPropertyName", Static)!;
        var island = Wrath("Resources.Localization.Content.OccultCrescent");
        islandCulture = island.GetProperty("Culture", Static)!;
        islandLabel = island.GetProperty("SliderShouldBeLow", Static)!;
        var manager = (ResourceManager)island.GetProperty("ResourceManager", Static)!.GetValue(null)!;
        nativeChinese = manager.GetString(islandLabel.Name, CultureInfo.GetCultureInfo("zh-Hans"))!;
        nativeEnglish = manager.GetString(islandLabel.Name, CultureInfo.GetCultureInfo("en-US"))!;
        Assert(nativeChinese != nativeEnglish, "Expected an existing Chinese Occult Crescent label");
    }

    internal void Check(bool enabled)
    {
        var thread = CultureInfo.CurrentUICulture;
        var saved = islandCulture.GetValue(null);
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            islandCulture.SetValue(null, null); // Wrath does not assign Culture on this group.
            foreach (var code in new[] { "zh", "en", "tw", "ja", "zh" })
            {
                language = code;
                change.Invoke(null, [code]);
                var cn = enabled && code == "zh";
                var label = target.Invoke(null, ["UIMouseOverTarget", false]);
                Assert(Equals(label, cn ? "鼠标悬停的界面目标" : "UI-MouseOver Target"), $"Target {code} {enabled}: {label}");
                Assert(Equals(islandLabel.GetValue(null), cn ? nativeChinese : nativeEnglish), "Wrong implicit resource culture");
            }
            // If the launch thread already matched the language, Wrath leaves its resource
            // culture unset. A later render thread can have a different language.
            var anchor = Wrath("Resources.Localization.UI.AutoRotation.AutoRotationUI").GetProperty("Culture", Static)!;
            var languageBefore = anchor.GetValue(null);
            try
            {
                anchor.SetValue(null, null);
                Assert(Equals(islandLabel.GetValue(null), enabled ? nativeChinese : nativeEnglish),
                    "Wrath language fallback across threads");
            }
            finally { anchor.SetValue(null, languageBefore); }
            if (enabled && !inspected)
            {
                InspectPatchedScreens();
                inspected = true;
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = thread;
            islandCulture.SetValue(null, saved);
        }
    }

    private void InspectPatchedScreens()
    {
        var harmony = AssemblyLoadContext.Default.Assemblies.Single(a => a.GetName().Name == "0Harmony");
        var current = harmony.GetType("HarmonyLib.PatchProcessor")!.GetMethod("GetCurrentInstructions",
            [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
        var field = harmony.GetType("HarmonyLib.CodeInstruction")!.GetField("operand")!;
        var screens = (IDictionary)adapter.GetField("Screens", Static)!.GetValue(null)!;
        var hash = adapter.Assembly.GetType("LocalToolkit.PluginCompatibility")!.GetMethod("Fingerprint", Static)!;
        var sites = 0;
        foreach (DictionaryEntry item in screens)
        {
            var screen = item.Value!;
            object Read(string name) => screen.GetType().GetProperty(name)!.GetValue(screen)!;
            var type = plugin.GetType((string)Read("Type"), true)!;
            var method = type.GetMethods(Static | Flags.Instance | Flags.DeclaredOnly)
                .Single(m => m.Name == (string)Read("Method") && Equals(hash.Invoke(null, [m]), item.Key));
            var operands = ((IEnumerable)current.Invoke(null, [method, int.MaxValue, null])!).Cast<object>()
                .Select(i => field.GetValue(i)).ToArray();
            var pairs = (Dictionary<string, string>)Read("Text");
            int literals = 0, dynamicLabels = 0;
            for (var i = 0; i < operands.Length; i++)
            {
                if (operands[i] is not MethodInfo mi || mi.DeclaringType != adapter) continue;
                Assert(operands[i - 1] is MemberInfo { Name: "get_Culture" or "_gameCulture" } culture &&
                       culture.DeclaringType!.Assembly == plugin, "Language read from wrong plugin");
                if (mi.Name is "DisplayText" or "ModeText") { dynamicLabels++; continue; }
                if (mi.Name == "ModeNames")
                {
                    var mode = mi.GetGenericArguments().Single();
                    var labels = (IDictionary)mi.Invoke(null, [CultureInfo.GetCultureInfo("zh-Hans")])!;
                    var lowest = Enum.Parse(mode, "Lowest_Current");
                    Assert(labels.Count == Enum.GetValues(mode).Length &&
                        Equals(labels[lowest], mode.Name == "DPSRotationMode" ? "当前 HP 数值最低" : "当前 HP 百分比最低"),
                        "Target mode labels");
                    Assert(mi.Invoke(null, [CultureInfo.GetCultureInfo("zh-Hant")]) == null, "Target mode language");
                    dynamicLabels++;
                    continue;
                }
                var source = (string)operands[i - 3]!;
                var translated = (string)operands[i - 2]!;
                Assert(mi.Name == "SelectText" && pairs[source] == translated && source != translated, "Wrong label " + source);
                Assert(Equals(mi.Invoke(null, [source, translated, CultureInfo.GetCultureInfo("zh-Hans")]), translated)
                    && Equals(mi.Invoke(null, [source, translated, CultureInfo.GetCultureInfo("en")]), source), "Language " + source);
                Assert(source.Split("##").Skip(1).SequenceEqual(translated.Split("##").Skip(1)), "Widget ID " + source);
                literals++;
            }
            Assert(literals == (int)Read("Literals") && dynamicLabels == (int)Read("Dynamic"), "Missing patches on " + method);
            sites += literals + dynamicLabels;
        }
        var lookup = adapter.GetMethod("DisplayText", Static)!;
        foreach (var (source, translation) in display)
        {
            foreach (var code in new[] { "zh-Hans", "en-US", "zh-Hant" })
                Assert(Equals(lookup.Invoke(null, [source, CultureInfo.GetCultureInfo(code)]),
                    code == "zh-Hans" ? translation : source), "Dynamic label " + source);
        }
        Console.WriteLine($"PASS WrathCombo {screens.Count} screens, {sites} sites, {display.Count} dynamic labels and real target selector");
    }
}
