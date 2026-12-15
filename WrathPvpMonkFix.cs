using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Temporary workaround for the custom ST button in WrathCombo 1.0.4.29.
// Patch only MNKPvP_Burst. The job, PvP, preset, button and buff checks all
// remain Wrath's own, as do target selection, cooldowns and action execution.
internal sealed class WrathPvpMonkFix : IDisposable
{
    private const string Owner = "local.localtoolkit.wrath-pvp-monk";
    private const string Functions = "WrathCombo.CustomComboNS.Functions.CustomComboFunctions";
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private readonly DailyStartup daily;
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private TargetHarmonyPatch? patch;
    private Assembly? provider;
    private long nextProbe;
    private long retryRemoval;
    private bool disposed;
    internal ToolboxPreferences Preferences { get; }
    internal string Status { get; private set; } = "补丁已关闭。";

    internal WrathPvpMonkFix(DailyStartup daily, IDalamudPluginInterface pi, ToolboxPreferences preferences,
        IFramework framework, IPluginLog log)
    {
        this.daily = daily;
        this.pi = pi;
        this.framework = framework;
        this.log = log;
        Preferences = preferences;
        framework.Update += Update;
    }

    private void Update(IFramework sender)
    {
        if (disposed || sender.IsFrameworkUnloading) return;
        if (retryRemoval != 0 && (Environment.TickCount64 < retryRemoval || !Release())) return;
        var enabled = Preferences.Current.WrathPvpMonkFix;
        if (!enabled || !daily.Ready || daily.Maintenance)
        {
            if (provider != null && !Release()) return;
            nextProbe = 0;
            Status = !enabled ? "补丁已关闭。" : "等待 Daily 兼容检查完成或退出安装与更新模式。";
            return;
        }
        var now = Environment.TickCount64;
        if (now < nextProbe) return;
        nextProbe = now + 2000;
        try
        {
            // On an unsupported build, wait for a reload or an explicit toggle.
            if (provider != null && pi.GetPlugin(provider) is { IsLoaded: true }) return;
            if (!Release()) return;
            provider = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a =>
                a.GetName().Name == "WrathCombo" && pi.GetPlugin(a) is { IsLoaded: true });
            if (provider == null)
            {
                Status = "等待 WrathCombo 加载。";
                return;
            }
            var candidate = CreatePatch(provider);
            candidate.Install(asTranspiler: true);
            patch = candidate;
            Status = "已接入 WrathCombo 1.0.4.29 的武僧 PvP 连击判断。";
            log.Information("[PvP] {Status}", Status);
        }
        catch (Exception ex)
        {
            Status = "未应用补丁。请核对 WrathCombo 版本和卫月日志。";
            log.Warning("[PvP] 武僧连击补丁未应用。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    private bool Release()
    {
        try { patch?.Remove(); }
        catch (Exception ex)
        {
            Status = "撤销补丁失败，正在重试。请查看卫月日志。";
            if (retryRemoval == 0)
                log.Warning("[PvP] 武僧连击补丁撤销失败。{Error}", DiagnosticPrivacy.Error(ex));
            retryRemoval = Environment.TickCount64 + 5000;
            return false;
        }
        provider = null;
        patch = null;
        retryRemoval = 0;
        return true;
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
        Release();
    }

    private static TargetHarmonyPatch CreatePatch(Assembly wrath)
    {
        if (wrath.GetName() is not { Name: "WrathCombo", Version: { } version } || version != new Version(1, 0, 4, 29))
            throw new NotSupportedException("仅适配 WrathCombo 1.0.4.29。");
        var burst = wrath.GetType("WrathCombo.Combos.PvP.MNKPvP+MNKPvP_Burst", true)!;
        var invoke = burst.GetMethod("Invoke", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(uint)])!;
        var helper = wrath.GetType("WrathCombo.Native.CustomActionHelper", true)!;
        var ready = wrath.GetType(Functions, true)!.GetMethod("ActionReady", [typeof(uint), typeof(bool), typeof(bool)])!;
        if (!PluginCompatibility.MatchesMethods(wrath, invoke, ready,
                helper.GetMethod("OneButtonRotationChecker")!, helper.GetMethod("GetActionId")!))
            throw new NotSupportedException("武僧 PvP 连击或自定义按键逻辑已变化。");
        return new(invoke, typeof(WrathPvpMonkFix).GetMethod(nameof(CreateTranspiler), PrivateStatic)!, Owner);
    }

    private static DynamicMethod CreateTranspiler(MethodBase original)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("ResumeWrathMonkCombo", sequence, [sequence],
            typeof(WrathPvpMonkFix).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(WrathPvpMonkFix).GetMethod(nameof(Rewrite), PrivateStatic)!);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable Rewrite(IEnumerable source)
    {
        var type = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var labels = type.GetField("labels")!;
        var make = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var code = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        foreach (var item in source) code.Add(item);
        OpCode Op(int i) => (OpCode)opcode.GetValue(code[i])!;
        object? Arg(int i) => operand.GetValue(code[i]);
        IList Labels(int i) => (IList)labels.GetValue(code[i])!;
        bool Calls(int i, string owner, string name) => Op(i) == OpCodes.Call &&
            Arg(i) is MethodInfo m && m.Name == name && m.DeclaringType?.FullName == owner;
        bool Loads(int i, int value) => Op(i) == OpCodes.Ldc_I4 && Equals(Arg(i), value);

        // Validate the actual Harmony stream too. An earlier patch could have
        // moved the return or changed the continuation despite a known DLL.
        if (code.Count != 206 || !Calls(52, Functions, "get_LocalPlayer") || !Loads(53, 3170) ||
            !Calls(54, "WrathCombo.Extensions.StatusExtensions", "HasStatus") ||
            (Op(55) != OpCodes.Brfalse_S && Op(55) != OpCodes.Brfalse) || !Labels(61).Contains(Arg(55)) ||
            !Calls(56, Functions, "get_ComboAction") || !Loads(57, 41446) ||
            (Op(58) != OpCodes.Bne_Un_S && Op(58) != OpCodes.Bne_Un) || !Labels(61).Contains(Arg(58)) ||
            Op(59) != OpCodes.Ldarg_1 || Op(60) != OpCodes.Ret || Labels(59).Count + Labels(60).Count != 0 ||
            !Loads(61, 119004) || !Loads(162, 29476) || Labels(162).Count == 0 ||
            Op(163) != OpCodes.Ldc_I4_0 || Op(164) != OpCodes.Ldc_I4_0 || !Calls(165, Functions, "ActionReady"))
            throw new NotSupportedException("武僧连击分支与已验证版本不一致。");

        // Fire Resonance + Pouncing Coeurl: a native button can return itself,
        // but the virtual ST button needs the existing combo readiness chain.
        var resume = Labels(162)[0];
        code.Insert(59, make.Invoke([OpCodes.Ldarg_1, null]));
        code.Insert(60, make.Invoke([OpCodes.Ldc_I4, 1_000_000]));
        code.Insert(61, make.Invoke([OpCodes.Beq, resume]));
        return code;
    }
}
