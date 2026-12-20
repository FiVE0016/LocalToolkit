using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Flags = System.Reflection.BindingFlags;

const Flags stat = Flags.Public | Flags.NonPublic | Flags.Static;
const Flags inst = Flags.Public | Flags.NonPublic | Flags.Instance;
if (args.Length < 3) throw new ArgumentException("Expected <hooks-directory> <LocalToolkit.dll> <supplemented-plugin.dll> [...]");
// Use Dalamud's assembly loader, without constructing plugins or starting a game session.
var hooks = Path.GetFullPath(args[0]);
var kitPath = Path.GetFullPath(args[1]);
var files = args.Skip(2).Select(Path.GetFullPath).ToArray();
AssemblyLoadContext.Default.Resolving += (c, n) => File.Exists(Path.Combine(hooks, n.Name + ".dll")) ? c.LoadFromAssemblyPath(Path.Combine(hooks, n.Name + ".dll")) : null;
var dalamud = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(hooks, "Dalamud.dll"));
var kit = new AssemblyLoadContext("LocalToolkit", true).LoadFromAssemblyPath(kitPath);
Type T(string n) => kit.GetType("LocalToolkit." + n, true)!;
var loaderType = dalamud.GetType("Dalamud.Plugin.Internal.Loader.PluginLoader", true)!;
var local = dalamud.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin", true)!;
var factory = loaderType.GetMethod("CreateFromAssemblyFile", stat)!;
var configure = local.GetMethod("SetupLoaderConfig", stat)!.CreateDelegate(factory.GetParameters()[1].ParameterType);
Console.WriteLine($"DLL {kit.GetName().Version} .NET {Environment.Version} Dalamud {dalamud.GetName().Version}");
object Mock(string name, Func<MethodInfo, object?[], object?> call)
{
    var proxy = DispatchProxy.Create(dalamud.GetType("Dalamud.Plugin." + name, true)!, typeof(Stub));
    ((Stub)proxy).Call = call;
    return proxy;
}
void Ensure(bool value, string desc) { if (!value) throw new InvalidOperationException(desc); }
var warnings = 0;
var log = Mock("Services.IPluginLog", (m, a) =>
{
    if (m.Name is "Warning" or "Error") warnings++;
    Console.WriteLine(m.Name + " " + string.Join(" ", a.SelectMany(v => v is object?[] arr ? arr : new object?[] { v })));
    return null;
});
int subscriptions = 0;
var fx = Mock("Services.IFramework", (m, _) =>
{
    if (m.Name == "add_Update") subscriptions++;
    if (m.Name == "remove_Update") subscriptions--;
    return null;
});
var owned = new Dictionary<Assembly, object>();
var loaded = false;
var dailyPlugin = Mock("IExposedPlugin", (m, _) => m.Name switch
{
    "get_InternalName" => "DailyRoutines", "get_IsLoaded" => loaded, _ => null,
});
var exposed = dalamud.GetType("Dalamud.Plugin.IExposedPlugin", true)!;
var installed = Array.CreateInstance(exposed, 0);
var pi = Mock("IDalamudPluginInterface", (m, a) => m.Name switch
{
    "GetPlugin" when a[0] is Assembly asm => owned.GetValueOrDefault(asm),
    "get_InstalledPlugins" => installed,
    _ => null,
});
var config = T("Configuration");
var legacy = Activator.CreateInstance(config)!;
var version = config.GetProperty("Version")!;
var boss = config.GetProperty("BossModChinese")!;
version.SetValue(legacy, 15);
boss.SetValue(legacy, false);
object? saved = null;
var pref = Activator.CreateInstance(T("ToolboxPreferences"), inst, null, [legacy, new Action<object>(v => saved = v)], null)!;
var startup = T("DailyStartup");
IDisposable Start() => (IDisposable)Activator.CreateInstance(startup, inst, null, [pi, fx, pref, log], null)!;
bool Advance(object instance, long milliseconds)
{
    startup.GetMethod("Check", inst)!.Invoke(instance, [milliseconds]);
    return (bool)startup.GetProperty("Ready", inst)!.GetValue(instance)!;
}
void Maintenance(object instance, bool value) => startup.GetMethod("SetMaintenance", inst)!.Invoke(instance, [value]);
using (var missing = Start())
{
    Ensure(!Advance(missing, 0) && Advance(missing, 2_000), "Missing Daily should not block integrations");
    Maintenance(missing, true);
    Ensure(Advance(missing, 3_000), "Do not claim to undo active patches");
}
using (var paused = Start())
{
    Ensure(!Advance(paused, 60_000), "Maintenance must not time out");
    Maintenance(paused, false);
    Ensure(!Advance(paused, 61_000) && Advance(paused, 63_000), "Allow registration after maintenance");
}
using (var disabled = Start())
{
    Ensure(!Advance(disabled, 0), "Allow other plugins time to register");
    installed = Array.CreateInstance(exposed, 1);
    installed.SetValue(dailyPlugin, 0);
    Ensure(!Advance(disabled, 1_000) && !Advance(disabled, 44_000) && Advance(disabled, 45_000), "Bounded wait");
}
using (var maintenance = Start())
{
    Maintenance(maintenance, true);
    Ensure(!Advance(maintenance, 0) && !Advance(maintenance, 90_000), "Long installation");
    Maintenance(maintenance, false);
    Ensure(!Advance(maintenance, 91_000) && !Advance(maintenance, 103_000), "Premature release after maintenance");
    loaded = true;
    Ensure(Advance(maintenance, 103_400), "Still waiting after maintenance");
}
var canceled = Start();
canceled.Dispose();
Ensure(!Advance(canceled, 60_000) && subscriptions == 0, "Startup subscription leaked");
Console.WriteLine("PASS Daily startup, late registration, timeout, maintenance and unload");
var mgrType = T("PluginTranslationManager");
var update = mgrType.GetMethod("Update", inst)!;
var next = mgrType.GetField("nextCheck", inst)!;
var toggle = mgrType.GetMethod("SetEnabled", inst)!;
var sw = Stopwatch.StartNew();
using var gui = new TestGui();
static string Fields(string text) => string.Join("|", Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Order());
for (int round = 0; round < 2; round++)
{
    loaded = false;
    using var daily = Start();
    using var mgr = (IDisposable)Activator.CreateInstance(mgrType, inst, null, [daily, pref, pi, fx, log], null)!;
    object? Field(object o, string name) => o.GetType().GetField(name, inst)!.GetValue(o);
    var entries = ((IEnumerable)Field(mgr, "entries")!).Cast<object>().ToDictionary(o => (string)Field(o, "Id")!);
    void Tick()
    {
        next.SetValue(mgr, 0L);
        var peak = TimeSpan.Zero;
        for (var i = 0; i < 512; i++)
        {
            var start = Stopwatch.GetTimestamp();
            update.Invoke(mgr, [fx]);
            var duration = Stopwatch.GetElapsedTime(start);
            if (duration > peak) peak = duration;
            if (!entries.Values.Select(e => Field(e, "Translation")).Any(o =>
                    o?.GetType().GetProperty("Pending")?.GetValue(o) is true))
            {
                if (i > 0) Console.WriteLine($"UI attached in {i+1} ticks, longest update {peak.TotalMilliseconds:F1} ms");
                return;
            }
        }
        throw new InvalidOperationException("UI screen checks did not finish");
    }
    foreach (var e in entries.Values.Where(o => Field(o, "Category")!.ToString() is "Native" or "Reserved"))
        Ensure(Field(e, "Attach") == null, "Unexpected adapter: " + Field(e, "Id"));
    Ensure(!(bool)mgrType.GetMethod("Enabled", inst)!.Invoke(mgr, [entries["BossMod"]])!, "BossMod setting lost");
    var checks = new List<(string Id, Action<bool> Check)>();
    var languages = new List<Action<bool>>();
    int total = 0;
    void CheckAll(bool enabled) { foreach (var row in checks) row.Check(enabled); }
    var loaders = new List<IDisposable>();
    var providers = new List<Assembly>();
    foreach (var file in files)
    {
        var loader = (IDisposable)factory.Invoke(null, [file, configure])!;
        loaders.Add(loader);
        var plugin = (Assembly)loaderType.GetMethod("LoadDefaultAssembly")!.Invoke(loader, null)!;
        providers.Add(plugin);
        var id = plugin.GetName().Name!;
        var context = AssemblyLoadContext.GetLoadContext(plugin)!;
        owned.Add(plugin, Mock("IExposedPlugin", (m, _) => m.Name switch { "get_IsLoaded" => true, "get_InternalName" => id, _ => null }));
        using var json = kit.GetManifestResourceStream("PluginLocalization." + id + ".json")!;
        if (id == "LazyLoot")
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
            total += dict.Count;
            Ensure(dict.All(p => Fields(p.Key) == Fields(p.Value) &&
                p.Key.Split("##").Skip(1).SequenceEqual(p.Value.Split("##").Skip(1))), "LazyLoot placeholders and widget IDs");
            var ui = new LazyLootUiTests(plugin, kit, dict);
            checks.Add((id, on => ui.Check(on, Field(entries[id], "Translation"))));
            continue;
        }
        if (id == "AutoRetainer")
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
            total += dict.Count;
            Ensure(dict.All(p => Fields(p.Key) == Fields(p.Value) && !string.IsNullOrWhiteSpace(p.Value)), "AR placeholders");
            var ui = new AutoRetainerUiTests(plugin, kit, dict);
            checks.Add((id, on => ui.Check(on, Field(entries[id], "Translation"))));
            continue;
        }
        if (id == "Questionable")
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
            var lang = context.LoadFromAssemblyName(plugin.GetReferencedAssemblies().Single(n => n.Name == "I18N.DotNet"));
            var localizer = lang.GetType("I18N.DotNet.GlobalLocalizer", true)!.GetProperty("Localizer")!.GetValue(null)!;
            var load = localizer.GetType().GetMethod("LoadXML", [typeof(string), typeof(string)])!;
            var xml = Path.Combine(Path.GetDirectoryName(file)!, "Resources", "I18N.xml");
            load.Invoke(localizer, [xml, "zh-cn"]);
            var localize = plugin.GetType("Questionable.Utils.LocalizeShortcut", true)!.GetMethod("_L", stat)!;
            var plain = lang.GetType("I18N.DotNet.PlainString", true)!;
            total += dict.Count;
            languages.Add(chinese => load.Invoke(localizer, [xml, chinese ? "zh-cn" : "en"]));
            checks.Add((id, on =>
            {
                foreach (var (key, val) in dict)
                {
                    Ensure(Fields(key) == Fields(val), "Format " + key);
                    var str = (string)localize.Invoke(null, [Activator.CreateInstance(plain, key)])!;
                    Ensure(str == (on ? val : key), "QST " + key + " got " + str);
                }
            }
            ));
            continue;
        }
        var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string[]>>>(json)!;
        var zh = CultureInfo.GetCultureInfo(id == "WrathCombo" ? "zh-Hans" : "zh");
        foreach (var (group, pairs) in data)
        {
            var cls = plugin.GetType(group, true)!;
            var prop = cls.GetProperty("ResourceManager", stat)!;
            cls.GetProperty("Culture", stat)!.SetValue(null, zh);
            var old = (ResourceManager)prop.GetValue(null)!;
            total += pairs.Count;
            var neutral = old.GetResourceSet(CultureInfo.InvariantCulture, true, true)!;
            var retained = neutral.Cast<DictionaryEntry>().Select(d => (string)d.Key).Where(k => !pairs.ContainsKey(k)).ToDictionary(k => k, k => old.GetString(k, zh));
            foreach (var (key, pair) in pairs)
            {
                Ensure(pair.Length == 2 && !string.IsNullOrWhiteSpace(pair[1]) && old.GetString(key, CultureInfo.InvariantCulture) == pair[0], "Original " + key);
                Ensure(Fields(pair[0]) == Fields(pair[1]), "Fields " + key);
            }
            checks.Add((id, on =>
            {
                var current = (ResourceManager)prop.GetValue(null)!;
                Ensure(ReferenceEquals(old, current) != on, "Owner " + group);
                foreach (var (key, pair) in pairs)
                {
                    var value = current.GetString(key, zh);
                    Ensure(value == (on ? pair[1] : old.GetString(key, zh)), "Localized " + key + " got " + value);
                    foreach (var language in new[] { "en", "ja", "zh-Hant", "zh-TW" })
                    {
                        var culture = CultureInfo.GetCultureInfo(language);
                        Ensure(current.GetString(key, culture) == old.GetString(key, culture), "Non-zh " + key);
                    }
                    if (cls.GetProperty(key, stat) is { PropertyType: var t } getter && t == typeof(string))
                        Ensure((string?)getter.GetValue(null) == value, "Getter " + key);
                }
                Ensure(retained.All(p => current.GetString(p.Key, zh) == p.Value), "Native " + group);
            }
            ));
        }
    }
    var wrath = providers.SingleOrDefault(a => a.GetName().Name == "WrathCombo");
    if (wrath != null)
    {
        Ensure(Field(entries["WrathCombo"], "Category")!.ToString() == "Interface", "Wrath interface category");
        var display = new WrathUiTests(wrath, kit, log);
        checks.Add(("WrathCombo", display.Check));
    }
    CheckAll(false);
    Ensure(!Advance(daily, 0) && !Advance(daily, 12_000), "Daily must finish loading before patching");
    Tick();
    Ensure(Field(entries["WrathCombo"], "Translation") == null, "Wrath attached too early");
    foreach (var row in checks) row.Check(Field(entries[row.Id], "Category")!.ToString() != "Interface");
    loaded = true;
    Ensure(Advance(daily, 12_400), "Daily completed but the adapters did not resume");
    sw.Restart(); Tick(); Console.WriteLine("First scan " + sw.ElapsedMilliseconds + " ms");
    var attached = Field(entries["WrathCombo"], "Translation");
    if (wrath != null)
    {
        Ensure(attached != null && Field(attached, "debugRequested") is false, "Debug should be deferred");
        Tick();
        Ensure(Field(attached!, "debugRequested") is false, "Debug tab not open");
        attached!.GetType().GetMethod("RequestDebug", inst)!.Invoke(attached, null);
        Tick();
    }
    CheckAll(true);
    foreach (var change in languages) change(false);
    Tick();
    foreach (var row in checks) row.Check(row.Id != "Questionable");
    foreach (var change in languages) change(true);
    Tick();
    CheckAll(true);
    foreach (var entry in entries.Values) if (Field(entry, "Translation") != null) entry.GetType().GetField("Recheck", inst)!.SetValue(entry, true);
    Tick();
    Ensure(ReferenceEquals(attached, Field(entries["WrathCombo"], "Translation")), "Recheck must reuse the same verified Wrath adapter");
    CheckAll(true);
    var disabled = new HashSet<string>();
    foreach (var name in providers.Select(p => p.GetName().Name!))
    {
        toggle.Invoke(mgr, [entries[name], false]);
        Tick();
        Ensure(Field(entries[name], "Translation") == null, "enabled after disabling " + name);
        disabled.Add(name);
        foreach (var row in checks) row.Check(!disabled.Contains(row.Id));
        Ensure(((HashSet<string>)config.GetProperty("DisabledTranslations")!.GetValue(saved)!).SetEquals(disabled), "independent switches");
        Ensure((int)version.GetValue(saved)! >= 17 && !(bool)boss.GetValue(saved)! && (int)version.GetValue(legacy)! == 15, "legacy settings");
    }
    CheckAll(false);
    foreach (var name in providers.Select(p => p.GetName().Name!)) toggle.Invoke(mgr, [entries[name], true]);
    Tick();
    CheckAll(true);
    owned.Clear();
    if (round == 0) Tick();
    else mgr.Dispose();
    CheckAll(false);
    foreach (var loader in loaders) loader.Dispose();
    Ensure(warnings == 0, "Unexpected warning");
    Console.WriteLine($"PASS round {round + 1}: {total} entries, {checks.Count} groups, original languages, independent switches, legacy settings, recheck, restore");
}
Ensure(subscriptions == 0, "Update still subscribed after disposal");
public class Stub : DispatchProxy
{
    public Func<MethodInfo, object?[], object?> Call = null!;
    protected override object? Invoke(MethodInfo? m, object?[]? args) => Call(m!, args ?? []);
}
