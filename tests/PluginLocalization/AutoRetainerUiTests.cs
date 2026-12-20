using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

internal sealed class AutoRetainerUiTests(Assembly plugin, Assembly kit, Dictionary<string, string> dict)
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private const string Option = "Don't disable other plugins during Multi Mode";
    private const string Anomaly = "Wrath Combo autorotation is on. Autoretainer has turned it off.";
    private readonly Type adapter = kit.GetType("LocalToolkit.AutoRetainerChinese", true)!;
    private readonly AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(plugin)!;
    private bool inspected;

    private static void Verify(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("AutoRetainer " + name);
    }

    internal void Check(bool enabled, object? current)
    {
        Verify(enabled == (current != null), "switch state");
        // The real controls are built once when AutoRetainer starts. Exercise the
        // actual search getter without opening a window or constructing the plugin.
        var nui = context.LoadFromAssemblyName(plugin.GetReferencedAssemblies().Single(n => n.Name == "NightmareUI"));
        var builder = Activator.CreateInstance(nui.GetType("NightmareUI.PrimaryUI.NuiBuilder", true)!)!;
        var widget = nui.GetType("NightmareUI.PrimaryUI.Components.ImGuiWidget", true)!;
        var control = RuntimeHelpers.GetUninitializedObject(widget);
        widget.GetField("NuiBuilder", Instance)!.SetValue(control, builder);
        widget.GetField("Label", Instance)!.SetValue(control, Option);
        bool Find(string filter)
        {
            builder.GetType().GetField("Filter", Instance)!.SetValue(builder, filter);
            return (bool)widget.GetProperty("ShouldHighlight", Instance)!.GetValue(control)!;
        }
        Verify(Find("disable other plugins") && Find("多角色模式") == enabled, "bilingual search and unpatch");
        Verify(Equals(widget.GetField("Label", Instance)!.GetValue(control), Option), "cached label mutated");
        if (!enabled || inspected) return;
        var skipped = (IReadOnlyList<string>)adapter.GetProperty("Unmatched")!.GetValue(current)!;
        Verify(skipped.Count == 0, "unmatched: " + string.Join(", ", skipped));
        string ConvertLabel(string text, string method = "Display") =>
            (string)adapter.GetMethod(method, Static)!.Invoke(null, [text])!;
        Verify(ConvertLabel(Option) == dict[Option] && ConvertLabel(Anomaly, "Message") == dict[Anomaly], "multi mode");
        Verify(ConvertLabel("Multi###original") == dict["Multi"] + "###original" &&
               ConvertLabel("##Multi") == "##Multi" && ConvertLabel("/wrath auto off") == "/wrath auto off",
            "control IDs and commands");
        Verify(ConvertLabel("Session expires in 13 hours", "Message") ==
            string.Format(dict["Session expires in {0} hours"], 13), "timer");
        Verify(ConvertLabel("Session expires in 2 days 15 hours", "Message") ==
            "会话将在 2 天 15 小时后过期", "multi-day timer before generic hours");
        var tab = adapter.GetMethod("Tab", Static)!;
        Verify(Equals(tab.Invoke(null, ["Retainers", "tabbar"]), dict["Retainers"]) &&
               Equals(tab.Invoke(null, ["Retainers", "unrelated"]), "Retainers"), "tab scope");

        var harmony = AssemblyLoadContext.Default.Assemblies.Single(a => a.GetName().Name == "0Harmony");
        var read = harmony.GetType("HarmonyLib.PatchProcessor")!.GetMethod("GetCurrentInstructions",
            [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
        var operand = harmony.GetType("HarmonyLib.CodeInstruction")!.GetField("operand")!;
        var patches = (IEnumerable)adapter.GetField("patches", Instance)!.GetValue(current)!;
        var methods = new HashSet<MethodBase>();
        int calls = 0, labels = 0, options = 0;
        foreach (var patch in patches)
        {
            var original = (MethodBase)patch.GetType().GetFields(Instance)
                .Single(f => f.FieldType == typeof(MethodBase)).GetValue(patch)!;
            var library = original.Module.Assembly;
            Verify(AssemblyLoadContext.GetLoadContext(library) == context &&
                (library.GetName().Name is "AutoRetainer" or "NightmareUI" or "NightmareUI.OtterGuiWrapper" ||
                 library.GetName().Name == "ECommons" && original.Name == "EzTabBar"), "isolation");
            Verify(methods.Add(original), "duplicate patch");
            var code = (IEnumerable)read.Invoke(null, [original, int.MaxValue, null])!;
            var operands = code.Cast<object>().Select(i => operand.GetValue(i)).ToArray();
            if (original.DeclaringType?.Name == "AutoRetainerWindow" && original.Name == "PreDraw")
                Verify(operands.Contains("###AutoRetainer"), "title ID");
            foreach (var op in operands)
            {
                if (op is MethodInfo method && method.DeclaringType == adapter) calls++;
                if (op is string value && dict.ContainsValue(value)) labels++;
            }
        }
        var trouble = plugin.GetType("AutoRetainer.UI.MainWindow.TroubleshootingUI", true)!;
        var draw = trouble.GetMethod("Draw", Static)!;
        var raw = ((IEnumerable)read.Invoke(null, [draw, int.MaxValue, null])!).Cast<object>()
            .Select(i => operand.GetValue(i)).ToArray();
        for (var i = 2; i < raw.Length; ++i)
        {
            if (raw[i] is not MethodInfo { Name: "CheckExpertSetting" }) continue;
            var key = (string)raw[i - 2]!;
            Verify(ConvertLabel($"Expert setting \"{key}\" differs from default", "Message") ==
                $"专家设置「{dict[key]}」与默认值不同。", "expert message " + key);
            options++;
        }
        Verify(options == 18, "expert option coverage");
        Verify(calls >= 25 && labels >= 100, "insufficient translated sites");
        Verify(methods.Any(m => m.DeclaringType?.Name == "AnomalyWindow" && m.Name == "Draw") &&
               methods.All(m => m.Name != "RunPluginStateDetection" && m.Name != "get_Path"), "render-only patches");
        Console.WriteLine($"PASS AutoRetainer {methods.Count} scoped methods, {labels} labels, {calls} display calls, {options} expert messages");
        inspected = true;
    }
}
