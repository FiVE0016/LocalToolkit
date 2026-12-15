using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Diagnostics;
using System.Collections;
using BF = System.Reflection.BindingFlags;
const BF Inst = BF.NonPublic | BF.Public | BF.Instance;
const BF Stat = BF.NonPublic | BF.Public | BF.Static;
if (args.Length != 3) throw new ArgumentException("Expected <hooks-directory> <BossMod-directory> <LocalToolkit.dll>");
args = args.Select(Path.GetFullPath).ToArray();
var ctx = AssemblyLoadContext.Default;
var sdk = args[0]; var dir = args[1];
ctx.Resolving += (c, n) => { var p = Path.Combine(sdk, n.Name + ".dll"); return File.Exists(p) ? c.LoadFromAssemblyPath(p) : null; };
var dalamud = ctx.LoadFromAssemblyPath(Path.Combine(sdk, "Dalamud.dll"));
var h = ctx.LoadFromAssemblyPath(Path.Combine(sdk, "0Harmony.dll")).GetType("HarmonyLib.Harmony")!;
var kit = new AssemblyLoadContext("TK", true).LoadFromAssemblyPath(args[2]);
var type = kit.GetType("LocalToolkit.BossModChinese", true)!;
var log = DispatchProxy.Create(dalamud.GetType("Dalamud.Plugin.Services.IPluginLog", true)!, typeof(Proxy));
var fx = DispatchProxy.Create(dalamud.GetType("Dalamud.Plugin.Services.IFramework", true)!, typeof(Proxy));
var prefs = Activator.CreateInstance(kit.GetType("LocalToolkit.ToolboxPreferences", true)!, Inst, null, [null, null], null);
var ui = Activator.CreateInstance(type, Inst, null, [prefs, null, fx, log], null)!;
object? Call(string method, params object[] args) => type.GetMethod(method, Inst)!.Invoke(ui, args);
var failures = 0;
void Check(bool ok, string label) { Console.WriteLine((ok ? "PASS " : "FAIL ") + label); if (!ok) failures++; }
var screens = (IDictionary)type.GetField("Screens", Stat)!.GetValue(null)!;
var labels = (IDictionary)type.GetField("Labels", Stat)!.GetValue(null)!;
var processor = h.Assembly.GetType("HarmonyLib.PatchProcessor", true)!;
var current = processor.GetMethod("GetCurrentInstructions", [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
var operand = h.Assembly.GetType("HarmonyLib.CodeInstruction", true)!.GetField("operand")!;
string[] DisplayStrings(MethodInfo target) =>
    ((IEnumerable)current.Invoke(null, [target, int.MaxValue, null])!).Cast<object>()
        .Select(instruction => operand.GetValue(instruction)).OfType<string>().ToArray();
Console.WriteLine("Screens " + screens.Count + " Labels " + labels.Count);
for (int round = 0; round < 3; round++)
{
    var sub = new AssemblyLoadContext("boss" + round, true);
    sub.Resolving += (c, n) => { var path = Path.Combine(dir, n.Name + ".dll"); return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null; };
    using var input = File.OpenRead(Path.Combine(dir, "BossMod.dll"));
    var b = sub.LoadFromStream(input);
    Type T(string n) => b.GetType("BossMod." + n, true)!;
    var attr = T("PropertyDisplayAttribute");
    var cc = T("ActionTweaks.CustomCombos.CustomComboConfig").GetField("Enabled")!;
    string Label() => (string)attr.GetProperty("Label")!.GetValue(cc.GetCustomAttribute(attr)!)!;
    var before = Label();
    Check(before == "Enable custom combos", "original " + before);
    var status = T("AI.AIWindow").GetMethod("DrawStatus", Inst)!;
    var originalStatus = DisplayStrings(status);
    Check(originalStatus.Contains("Not following") && originalStatus.Contains(" goal zone"), "original AI status");
    var watch = Stopwatch.StartNew(); Call("Begin", b); long peak = 0;
    var pending = type.GetField("pending", Inst)!.GetValue(ui)!;
    while ((int)pending.GetType().GetProperty("Count")!.GetValue(pending)! > 0)
    {
        var start = watch.ElapsedMilliseconds; Call("ApplyBatch"); peak = Math.Max(peak, watch.ElapsedMilliseconds - start);
    }
    Console.WriteLine("apply " + watch.ElapsedMilliseconds + " ms, max batch " + peak);
    var patches = (IList)type.GetField("patches", Inst)!.GetValue(ui)!;
    Check(patches.Count == screens.Count, "all verified UI targets attached " + patches.Count);
    var localized = DisplayStrings(status);
    Check(localized.Contains("未跟随") && localized.Contains("正在跟随 ") && localized.Contains(" 个目标区域") &&
          localized.Contains("空闲") && !localized.Contains("Not following") && localized.Contains("f0"),
          "AI status localized with distance format intact");
    Console.WriteLine("current " + Label());
    Check(Label().StartsWith("启用自定义连招"), "field attributes live");
    var assemblyTypes = b.GetTypes().Where(t => t.BaseType?.FullName == "BossMod.ConfigNode").ToList();
    var translated = 0; var raw = 0;
    foreach (var t in assemblyTypes) foreach (var f in t.GetFields(Inst))
    {
        if (f.GetCustomAttribute(attr) is not { } display) continue;
        var label = (string)attr.GetProperty("Label")!.GetValue(display)!;
        if (labels.Contains(label) && !Equals(label, labels[label])) raw++; else if (labels.Values.Cast<string>().Contains(label)) translated++;
    }
    Check(raw == 0 && translated > 90, "displayed " + translated + " untranslated " + raw);
    var cfg = T("ActionTweaks.CustomCombos.CustomComboConfig");
    Check(cfg.GetField("Enabled") != null && cfg.GetField("Slots") != null, "private settings keys retained");
    var option = T("Autorotation.StrategyOption"); var displayOption = Activator.CreateInstance(option, ["stays-English", "Automatic"])!;
    Check((string?)option.GetProperty("UIName")!.GetValue(displayOption) == "自动" && (string?)option.GetField("DisplayName")!.GetValue(displayOption) == "Automatic" && (string?)option.GetField("InternalName")!.GetValue(displayOption) == "stays-English", "rotation display only");
    var tabs = T("UITabs"); var tabsObj = Activator.CreateInstance(tabs)!; tabs.GetMethod("Select")!.Invoke(tabsObj, ["Settings"]);
    Check((string?)tabs.GetField("_forceSelect", Inst)!.GetValue(tabsObj) == "Settings" && (string?)type.GetMethod("Tab", Stat)!.Invoke(null, ["Settings"]) == "设置###Settings", "internal tab key");
    var orig = b.GetType("BossMod.Autorotation.RotationModuleManager")!.GetMethod("Update", Inst)!;
    var get = h.GetMethod("GetPatchInfo", Stat)!;
    Check(get.Invoke(null, [orig]) == null, "rotation untouched by UI patches");
    watch.Restart(); Call("Detach"); Console.WriteLine("detach " + watch.ElapsedMilliseconds + " ms");
    Check(Label() == before && patches.Count == 0, "English after unload");
    Check(DisplayStrings(status).SequenceEqual(originalStatus), "original AI status restored after unload");
    sub.Unload();
}
((IDisposable)ui).Dispose();
Console.WriteLine("failures=" + failures);
return failures;
public class Proxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? m, object?[]? args)
    {
        if (m!.Name.Contains("Warning")) Console.WriteLine("WARNING " + string.Join(" ", (args ?? []).Select(o => o is Exception ex ? ex.GetType().Name + " " + ex.Message : o is object[] x ? string.Join(" ", x) : o)));
        return null;
    }
}
