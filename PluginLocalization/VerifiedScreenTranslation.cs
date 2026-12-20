using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Each plugin owns its own list of verified methods and display sites. Never translate
// arbitrary strings in a shared UI library or replace a whole method on a version match.
internal abstract class VerifiedScreenTranslation(
    Assembly provider, IPluginLog log, string owner, Dictionary<string, VerifiedScreenTranslation.Screen> screens,
    int wordCount, MethodInfo createPatch) : IPluginTranslation
{
    protected const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    protected const BindingFlags Callback = BindingFlags.NonPublic | BindingFlags.Static;
    protected sealed record Screen(string Type, string Method, string Hash, int Size, int[]? Labels,
        int[]? Text, string? Kind, string? Generic);
    protected readonly Assembly Provider = provider;
    protected readonly List<TargetHarmonyPatch> patches = [];
    private readonly Queue<Screen> pending = new(screens.Values);
    private readonly List<string> skipped = [];
    private readonly string name = provider.GetName().Name ?? "未知";

    public bool Pending => pending.Count > 0;
    public IReadOnlyList<string> Unmatched => skipped;
    public string Status => Pending ? $"正在检查界面 {screens.Count - pending.Count}/{screens.Count}" :
        $"界面 {patches.Count}/{screens.Count} 个方法，词典 {wordCount} 条";
    public bool TryRecheck() => !Pending && skipped.Count == 0;

    protected abstract MethodInfo? Resolve(Screen screen);

    public void Refresh()
    {
        if (!Pending) return;
        var start = Environment.TickCount64;
        do
        {
            var screen = pending.Dequeue();
            var label = screen.Type + "." + screen.Method;
            if (screen.Generic != null) label += "<" + screen.Generic + ">";
            try
            {
                var method = Resolve(screen);
                if (method == null || method.ContainsGenericParameters || method.GetMethodBody() == null ||
                    PluginCompatibility.Fingerprint(method) != screen.Hash)
                {
                    skipped.Add(label);
                    continue;
                }
                var patch = new TargetHarmonyPatch(method, createPatch, owner);
                patch.Install(asTranspiler: true);
                patches.Add(patch);
            }
            catch (Exception error)
            {
                skipped.Add(label);
                log.Warning("[{Plugin} 汉化] {Method} 保留原文。{Error}", name, label,
                    DiagnosticPrivacy.Error(error.GetBaseException()));
            }
        } while (Pending && Environment.TickCount64 - start < 4);
        if (!Pending)
            log.Information("[{Plugin} 汉化] {Version} · {Status}，跳过 {Skipped} 项。", name,
                Provider.GetName().Version?.ToString() ?? "未知", Status, skipped.Count);
    }

    protected static DynamicMethod BuildPatch(MethodBase original, Func<IEnumerable, string, IEnumerable> rewrite)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("Localize" + rewrite.Method.DeclaringType!.Name, sequence, [sequence],
            rewrite.Method.Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldstr, PluginCompatibility.Fingerprint(original));
        il.Emit(OpCodes.Call, rewrite.Method);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    // Labels are literal positions. Text marks the last instruction producing a display
    // string, so the original value can still be used as a key or a control ID elsewhere.
    protected static IEnumerable RewriteScreen(IEnumerable instructions, Screen screen,
        Func<string, string> display, MethodInfo translate, bool passFirstArgument = false,
        Func<MethodInfo, MethodInfo?>? enumNames = null)
    {
        var type = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var make = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var code = instructions.Cast<object>().ToArray();
        if (code.Length != screen.Size) throw new InvalidDataException("界面指令数发生变化。");
        for (var i = 0; i < code.Length; i++)
        {
            var item = code[i];
            result.Add(item);
            if (screen.Labels?.Contains(i) == true)
            {
                if (!Equals(opcode.GetValue(item), OpCodes.Ldstr) || operand.GetValue(item) is not string key)
                    throw new InvalidDataException("界面标签位置发生变化。");
                operand.SetValue(item, display(key));
            }
            if (screen.Text?.Contains(i) == true)
            {
                if (passFirstArgument) result.Add(make.Invoke([OpCodes.Ldarg_0, null]));
                result.Add(make.Invoke([OpCodes.Call, translate]));
            }
            if (enumNames != null && i + 2 < code.Length && Equals(opcode.GetValue(code[i + 1]), OpCodes.Ldnull) &&
                operand.GetValue(code[i + 2]) is MethodInfo combo && enumNames(combo) is { } names)
                result.Add(make.Invoke([OpCodes.Call, names]));
        }
        return result;
    }

    public void Dispose()
    {
        pending.Clear();
        for (var i = patches.Count - 1; i >= 0; --i)
        {
            try { patches[i].Remove(); }
            catch (Exception e) { log.Warning("[{Plugin} 汉化] 移除界面回调失败。{Error}", name, DiagnosticPrivacy.Error(e)); }
        }
        patches.Clear();
    }
}
