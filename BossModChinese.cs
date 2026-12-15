using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// All hooks are scoped to verified display methods in the currently loaded BossMod.
// Never intercept global ImGui, rewrite a plugin file, or translate a configuration key.
internal sealed class BossModChinese : IDisposable
{
    private const string Owner = "local.localtoolkit.bossmod-chinese";
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const BindingFlags Callback = BindingFlags.NonPublic | BindingFlags.Static;
    private sealed record Screen(string Type, string Method, string Hash, string Kind, Dictionary<string, string>? Text,
        string[]? AlternateHashes = null);
    private static readonly Dictionary<string, string> Labels = Read<Dictionary<string, string>>("labels");
    private static readonly Dictionary<string, string> Options = Read<Dictionary<string, string>>("options");
    private static readonly Dictionary<string, Screen> Screens = Read<Screen[]>("screens").ToDictionary(s => s.Hash);
    // A reviewed variant shares its screen's translations and must be queued only once.
    private static readonly Dictionary<string, string> AlternateKeys = Screens.Values
        .SelectMany(s => s.AlternateHashes ?? [], (s, alias) => (alias, s.Hash))
        .ToDictionary(pair => pair.alias, pair => pair.Hash);
    private readonly ToolboxPreferences preferences;
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly List<TargetHarmonyPatch> patches = [];
    private readonly Queue<Screen> pending = [];
    private Assembly? provider;
    private long nextQuery;
    private int skipped;
    private bool disposed;

    internal BossModChinese(ToolboxPreferences preferences, IDalamudPluginInterface pi, IFramework framework, IPluginLog log)
    {
        this.preferences = preferences;
        this.pi = pi;
        this.framework = framework;
        this.log = log;
        framework.Update += Update;
    }

    internal bool Enabled => preferences.Current.BossModChinese;
    internal string Status => !Enabled ? "已关闭。" : provider == null ? "等待 BossMod 加载。" :
        pending.Count > 0 ? "正在加载中文界面…" : skipped > 0
            ? $"已启用 {patches.Count} 项，另有 {skipped} 项界面接口未匹配，保留原文。"
            : "中文界面已启用。";

    internal void SetEnabled(bool value)
    {
        preferences.Update(c => c.BossModChinese = value);
        nextQuery = 0;
    }

    private static T Read<T>(string name)
    {
        using var stream = typeof(BossModChinese).Assembly.GetManifestResourceStream($"BossModChinese.{name}.json")
            ?? throw new InvalidDataException(name);
        return JsonSerializer.Deserialize<T>(stream)!;
    }

    private void Update(IFramework _)
    {
        if (disposed) return;
        try
        {
            if (!Enabled)
            {
                if (provider != null) Detach();
                return;
            }
            var now = Environment.TickCount64;
            if (now >= nextQuery || pending.Count != 0)
            {
                if (provider != null && !IsCurrent(provider)) Detach();
                if (provider == null && now >= nextQuery)
                {
                    nextQuery = now + 2_000;
                    var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(IsCurrent);
                    if (loaded != null) Begin(loaded);
                }
                if (pending.Count != 0) ApplyBatch();
                if (provider != null && pending.Count == 0) nextQuery = now + 2_000;
            }
        }
        catch (Exception error)
        {
            Detach();
            nextQuery = Environment.TickCount64 + 30_000;
            log.Warning(error, "[BossMod 汉化] 界面暂时保留原文。");
        }
    }

    private bool IsCurrent(Assembly assembly) => assembly.GetName().Name == "BossMod" &&
        pi.GetPlugin(assembly) is { IsLoaded: true, InternalName: "BossMod" };

    private void Begin(Assembly assembly)
    {
        provider = assembly;
        skipped = 0;
        foreach (var screen in Screens.Values) pending.Enqueue(screen);
    }

    private static string ScreenKey(MethodBase method)
    {
        var hash = PluginCompatibility.Fingerprint(method);
        return AlternateKeys.GetValueOrDefault(hash, hash);
    }

    // Bound the amount of work done in a single update when many windows are available.
    private void ApplyBatch()
    {
        var start = Environment.TickCount64;
        do
        {
            var screen = pending.Dequeue();
            try
            {
                var type = provider!.GetType(screen.Type, true)!;
                IEnumerable<MethodBase> candidates = screen.Method == ".ctor"
                    ? type.GetConstructors(Members).Where(c => !c.IsStatic)
                    : type.GetMethods(Members).Where(m => m.Name == screen.Method && !m.ContainsGenericParameters);
                var method = candidates.SingleOrDefault(m => ScreenKey(m) == screen.Hash);
                if (method == null) { ++skipped; continue; }
                var callback = screen.Kind switch
                {
                    "Property" => nameof(TranslateProperty),
                    "Category" or "Header" => nameof(TranslateHeading),
                    "Option" => nameof(TranslateOption),
                    "Tabs" or "Tree" or "Literal" => nameof(CreateDisplayPatch),
                    _ => throw new InvalidDataException(screen.Kind),
                };
                var patch = new TargetHarmonyPatch(method, typeof(BossModChinese).GetMethod(callback, Callback)!, Owner);
                if (screen.Kind == "Option") patch.InstallPostfix();
                else patch.Install(callback == nameof(CreateDisplayPatch));
                patches.Add(patch);
            }
            catch (Exception error)
            {
                ++skipped;
                log.Warning(error.GetBaseException(), "[BossMod 汉化] {Type}.{Method} 保留原文。", screen.Type, screen.Method);
            }
        } while (pending.Count != 0 && Environment.TickCount64 - start < 4);

        if (pending.Count == 0)
            log.Information("[BossMod 汉化] 已加载 {Count} 个界面方法，跳过 {Skipped} 个。", patches.Count, skipped);
    }

    private static string Label(string text) => !string.IsNullOrEmpty(text) && Labels.TryGetValue(text, out var cn) ? cn : text;

    // Reflection constructs new display metadata. Leave field names, dependency names,
    // versions, renderer types, serialized values and user-defined presets untouched.
    private static void TranslateProperty(ref string __0, ref string __2)
    {
        __0 = Label(__0);
        __2 = Label(__2);
    }

    private static void TranslateHeading(ref string __0)
    {
        if (string.IsNullOrEmpty(__0)) return;
        var split = __0.IndexOf(" / ", StringComparison.Ordinal);
        __0 = split < 0 ? Label(__0) : Label(__0[..split]) + " / " + Label(__0[(split + 3)..]);
    }

    private static void TranslateOption(ref string __result)
    {
        if (!string.IsNullOrEmpty(__result) && Options.TryGetValue(__result, out var value)) __result = value;
    }

    // UITabs.Select compares English names. Localize only its display operand, leaving
    // the comparison and unique identity intact. For categories the original ### path follows.
    private static string Tab(string name)
    {
        var text = Label(name);
        return text == name ? name : text + "###" + name;
    }

    private static DynamicMethod CreateDisplayPatch(MethodBase original)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("LocalizeBossModScreen", sequence, [sequence],
            typeof(BossModChinese).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldstr, ScreenKey(original));
        il.Emit(OpCodes.Call, typeof(BossModChinese).GetMethod(nameof(RewriteDisplay), Callback)!);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable RewriteDisplay(IEnumerable instructions, string hash)
    {
        var screen = Screens[hash];
        var type = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var make = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var code = instructions.Cast<object>().ToArray();
        var replacements = 0;
        for (var i = 0; i < code.Length; ++i)
        {
            var op = code[i];
            result.Add(op);
            if (screen.Kind == "Literal")
            {
                if (Equals(opcode.GetValue(op), OpCodes.Ldstr) && operand.GetValue(op) is string key &&
                    screen.Text!.TryGetValue(key, out var value))
                {
                    operand.SetValue(op, value);
                    replacements++;
                }
                continue;
            }
            if (i + 1 >= code.Length || !Equals(opcode.GetValue(op), OpCodes.Ldfld) ||
                operand.GetValue(op) is not FieldInfo field || field.FieldType != typeof(string) ||
                operand.GetValue(code[i + 1]) is not MethodInfo consumer ||
                consumer.DeclaringType?.FullName != "Dalamud.Bindings.ImGui.ImU8String")
                continue;
            var tab = screen.Kind == "Tabs";
            if (tab ? field.Name != "Item1" || consumer.Name != "op_Implicit"
                    : field.Name != "Name" || consumer.Name != "AppendFormatted") continue;
            var translate = typeof(BossModChinese).GetMethod(tab ? nameof(Tab) : nameof(Label), Callback)!;
            result.Add(make.Invoke([OpCodes.Call, translate]));
            ++replacements;
        }
        if (replacements == 0 || (screen.Kind != "Literal" && replacements != 1))
            throw new InvalidOperationException("BossMod 界面显示位置变化。");
        return result;
    }

    private void Detach()
    {
        provider = null;
        pending.Clear();
        for (var i = patches.Count - 1; i >= 0; --i)
        {
            try { patches[i].Remove(); }
            catch (Exception error) { log.Warning(error, "[BossMod 汉化] 无法移除中文界面回调。"); }
        }
        patches.Clear();
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
        Detach();
    }
}
