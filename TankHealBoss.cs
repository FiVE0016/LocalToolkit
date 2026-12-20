using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Intercept the two single-target candidate checks, not TrackPartyHealth.Update.
// The latter is also used by area heals, other modules and the UI.
internal sealed partial class TankHealBoss(IDalamudPluginInterface pi, IPluginLog log) : IDisposable
{
    private const string Healer = "BossMod.Autorotation.xan.HealerAI";
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private static Reader? active;
    private Reader? reader;
    private Assembly? boss;
    private TargetHarmonyPatch? patch;
    private long retryAt;
    private bool disposed;
    internal string Status { get; private set; } = "BossMod 沿用原设置";

    internal void Update(bool enabled)
    {
        if (disposed) return;
        if (!enabled)
        {
            Detach();
            retryAt = 0;
            Status = "BossMod 沿用原设置";
            return;
        }
        if (Environment.TickCount64 < retryAt) return;
        try
        {
            if (boss != null && pi.GetPlugin(boss) is { IsLoaded: true, InternalName: "BossMod" }) return;
            Detach();
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            var main = assemblies.FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == "BossMod" &&
                pi.GetPlugin(a) is { IsLoaded: true, InternalName: "BossMod" });
            if (main == null) { Status = "等待 BossMod"; return; }
            var rotations = assemblies.FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == "BossMod.Autorotation" &&
                a.GetType(Healer)?.GetField("Manager")?.FieldType.Assembly == main);
            if (rotations == null) { Status = "等待 BossMod 循环模块"; return; }
            var target = Target(main, rotations);
            if (target == null)
            {
                Status = "BossMod 版本未适配，沿用原设置";
                retryAt = Environment.TickCount64 + 30_000;
                return;
            }
            reader = new Reader(target.DeclaringType!, TankHealManager.Hold);
            patch = new TargetHarmonyPatch(target, typeof(TankHealBoss).GetMethod(nameof(CreatePatch), Static)!,
                "local.localtoolkit.boss-tank-heal");
            patch.Install(asTranspiler: true);
            Volatile.Write(ref active, reader);
            boss = main;
            Status = "BossMod 已接入，需启用治疗 AI";
        }
        catch (Exception e)
        {
            Detach();
            retryAt = Environment.TickCount64 + 30_000;
            Status = "BossMod 暂时沿用原设置";
            log.Warning("[无敌治疗] BossMod 联动暂停。{Type}", e.GetBaseException().GetType().Name);
        }
    }

    private static MethodInfo? Target(Assembly main, Assembly rotations)
    {
        if (!BossModRotationBuild.SupportsPair(main, rotations)) return null;
        var method = rotations.GetType(Healer)?.GetMethod("HealLowest",
            BindingFlags.DeclaredOnly | BindingFlags.NonPublic | BindingFlags.Instance);
        return method != null && PluginCompatibility.Fingerprint(method) ==
            "B1E5DA5F56EBA016FA763C9BB1ECA79AE6297DBE32D7C4D1A0F74D36EAE59C4B" ? method : null;
    }

    private static DynamicMethod CreatePatch(MethodBase original)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("BossTankHeal", sequence, [sequence],
            typeof(TankHealBoss).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(TankHealBoss).GetMethod(nameof(Rewrite), Static)!);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable Rewrite(IEnumerable instructions)
    {
        var code = instructions.Cast<object>().ToArray();
        if (code.Length != 159) throw new NotSupportedException();
        var type = code[0].GetType();
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var make = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        bool Is(int i, OpCode op) => Equals(opcode.GetValue(code[i]), op);
        object? Arg(int i) => operand.GetValue(code[i]);
        bool ReadAt(int i) => Is(i, OpCodes.Ldfld) && Arg(i) is FieldInfo { Name: "NoHealStatusRemaining" } &&
            Is(i + 1, OpCodes.Ldc_R4) && Equals(Arg(i + 1), 1.5f);
        if (!ReadAt(32) || !Is(30, OpCodes.Ldloc_3) || !Is(34, OpCodes.Bge_Un_S) ||
            !ReadAt(105) || !Is(101, OpCodes.Ldloc_S) || Arg(101) is not LocalVariableInfo { LocalIndex: 9 } ||
            !Is(107, OpCodes.Ble_Un_S) || Arg(109) is not FieldInfo { Name: "DoomRemaining" })
            throw new NotSupportedException("BossMod 单体治疗判断已更改。");
        var filter = typeof(TankHealBoss).GetMethod(nameof(Filter), Static)!;
        for (var i = 0; i < code.Length; i++)
        {
            result.Add(code[i]);
            if (i is not (32 or 105)) continue;
            // Preserve the native comparisons, Doom branch and candidate ranking.
            // Copy the exact slot load from the original array lookup in each path.
            var slot = i == 32 ? 30 : 101;
            result.Add(make.Invoke([OpCodes.Ldarg_0, null]));
            result.Add(make.Invoke([opcode.GetValue(code[slot]), Arg(slot)]));
            result.Add(make.Invoke([OpCodes.Call, filter]));
        }
        return result;
    }

    private static float Filter(float original, object module, int slot)
    {
        try { return Volatile.Read(ref active)?.Apply(original, module, slot) ?? original; }
        catch { return original; }
    }

    private void Detach()
    {
        if (reader != null) Interlocked.CompareExchange(ref active, null, reader);
        reader = null;
        boss = null;
        try { patch?.Remove(); }
        catch (Exception e) { log.Warning("[无敌治疗] 无法移除 BossMod 回调。{Type}", e.GetType().Name); }
        patch = null;
    }

    public void Dispose()
    {
        disposed = true;
        Detach();
    }
}
