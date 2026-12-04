using System.Collections;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace LocalToolkit;

internal sealed unsafe class WrathActionTargetAdapter(IDalamudPluginInterface pi, IPluginLog log,
    Func<uint, ulong, bool>? allowFinalAttack = null) : IDisposable
{
    private static readonly Guid WrathModule = new("aaab1449-c95d-4e8d-8b63-84f3c3061585");
    private static readonly Guid UpdatedWrathModule = new("484f5386-49db-45ed-99d9-5f49b28999f9");
    private static readonly MethodInfo Transpiler = typeof(WrathActionTargetAdapter).GetMethod(
        nameof(CreateTranspiler), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo Rewrite = typeof(WrathActionTargetAdapter).GetMethod(
        nameof(RewriteFinalCalls), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo InvokeOriginal = typeof(WrathActionTargetAdapter).GetMethod(
        nameof(RouteThenInvoke), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo InvokeOriginalUpdated = typeof(WrathActionTargetAdapter).GetMethod(
        nameof(RouteUpdatedThenInvoke), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo UseActionInvoke = typeof(ActionManager.Delegates.UseAction).GetMethod("Invoke")!;
    private static WrathActionTargetAdapter? active;

    private readonly ICallGateSubscriber<uint, ulong, bool, Vector3, ulong> route =
        pi.GetIpcSubscriber<uint, ulong, bool, Vector3, ulong>("MovementCastCoordinator.ManualTargetGuard.RouteKnownAction");
    private readonly Func<uint, ulong, bool>? finalAttack = allowFinalAttack;
    private TargetHarmonyPatch? patch;
    private FieldInfo? resolvedAction;
    private long nextProbe;
    private long nextWarning;
    private string? problem;
    private volatile bool useManualRoute;

    internal string? Hold(bool manualRoute = true)
    {
        useManualRoute = manualRoute;
        if (patch is { Installed: true } current && pi.GetPlugin(current.Assembly) is { IsLoaded: true })
        {
            Volatile.Write(ref active, this);
            return !manualRoute || route.HasFunction ? null : "WrathCombo 的自动技能目标接口尚未就绪。";
        }

        var now = Environment.TickCount64;
        if (now < nextProbe)
            return problem;
        nextProbe = now + 2_000;

        try
        {
            Release();
            RemovePatch();
            problem = null;
            var wrath = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                assembly.GetName().Name == "WrathCombo" && pi.GetPlugin(assembly) is { IsLoaded: true });
            if (wrath == null)
                return null;

            if (!Supports(wrath))
                return problem = "当前 WrathCombo 版本未验证，无法协调其自动技能的最终目标。";

            var target = wrath.GetType("WrathCombo.Data.ActionWatching", throwOnError: true)!.GetMethod(
                "UseActionDetour", BindingFlags.NonPublic | BindingFlags.Static)!;
            var body = target.GetMethodBody();
            var updated = wrath.ManifestModule.ModuleVersionId == UpdatedWrathModule;
            if (body?.GetILAsByteArray()?.Length != (updated ? 2022 : 1968) ||
                (!updated && body.LocalVariables[2].LocalType != typeof(uint)) ||
                !target.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(
                    UseActionInvoke.GetParameters().Select(parameter => parameter.ParameterType)))
                throw new InvalidOperationException("WrathCombo 自动技能方法与已验证的结构不一致。");
            if (updated)
            {
                resolvedAction = body.LocalVariables[1].LocalType.GetField("replacedWith", BindingFlags.Public | BindingFlags.Instance);
                if (resolvedAction?.FieldType != typeof(uint))
                    throw new InvalidOperationException("WrathCombo 最终技能 ID 与已验证的结构不一致。");
            }

            patch = new(target, Transpiler, "local.localtoolkit.wrath-action-target");
            patch.Install(asTranspiler: true);
            Volatile.Write(ref active, this);
            log.Information("WrathCombo 自动技能目标协调已就绪。");
            return !manualRoute || route.HasFunction ? null : "WrathCombo 的自动技能目标接口尚未就绪。";
        }
        catch (Exception error)
        {
            Warn(error);
            return problem = "暂时无法协调 WrathCombo 自动技能的最终目标。";
        }
    }

    internal void Release() => Interlocked.CompareExchange(ref active, null, this);

    internal static bool Supports(Assembly assembly) => assembly.GetName().Name == "WrathCombo" &&
        (assembly.ManifestModule.ModuleVersionId == WrathModule || assembly.ManifestModule.ModuleVersionId == UpdatedWrathModule);

    private static DynamicMethod CreateTranspiler(MethodBase original)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", throwOnError: true)!;
        var instructions = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("RewriteWrathActionTargets", instructions, [instructions],
            typeof(WrathActionTargetAdapter).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(original.Module.ModuleVersionId == UpdatedWrathModule ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Call, Rewrite);
        il.Emit(OpCodes.Castclass, instructions);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable RewriteFinalCalls(IEnumerable instructions, bool updated)
    {
        var instructionType = instructions.GetType().GetGenericArguments().Single();
        var opcode = instructionType.GetField("opcode")!;
        var operand = instructionType.GetField("operand")!;
        var makeInstruction = instructionType.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(instructionType))!;
        var count = 0;
        foreach (var instruction in instructions)
        {
            result.Add(instruction);
            if (!Equals(opcode.GetValue(instruction), OpCodes.Callvirt) || !Equals(operand.GetValue(instruction), UseActionInvoke))
                continue;

            // Preserve the original branch labels and pass Wrath's resolved action to the final check.
            opcode.SetValue(instruction, updated ? OpCodes.Ldloc_1 : OpCodes.Ldloc_2);
            operand.SetValue(instruction, null);
            result.Add(makeInstruction.Invoke([OpCodes.Call, updated ? InvokeOriginalUpdated : InvokeOriginal]));
            ++count;
        }

        if (count != 5)
            throw new InvalidOperationException("WrathCombo 最终技能调用与已验证的结构不一致。");
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool RouteUpdatedThenInvoke(ActionManager.Delegates.UseAction original, ActionManager* manager,
        ActionType type, uint actionId, ulong targetId, uint extraParam, ActionManager.UseActionMode mode,
        uint routeId, bool* areaTargeted, object? actionState)
    {
        var adapter = Volatile.Read(ref active);
        var resolved = type == ActionType.Action && actionState != null && adapter?.resolvedAction?.GetValue(actionState) is uint id ? id : 0;
        return RouteThenInvoke(original, manager, type, actionId, targetId, extraParam, mode, routeId, areaTargeted, resolved);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool RouteThenInvoke(ActionManager.Delegates.UseAction original, ActionManager* manager,
        ActionType type, uint actionId, ulong targetId, uint extraParam, ActionManager.UseActionMode mode,
        uint routeId, bool* areaTargeted, uint adjustedId)
    {
        var adapter = Volatile.Read(ref active);
        if (adapter != null && type == ActionType.Action && adjustedId is > 0 and < 1_000_000 &&
            (adapter.useManualRoute && adapter.route.HasFunction || adapter.finalAttack != null) && IsAutomaticWrathCall())
        {
            try
            {
                var routed = adapter.useManualRoute && adapter.route.HasFunction
                    ? adapter.route.InvokeFunc(adjustedId, targetId, false, default)
                    : targetId;
                if (routed == ulong.MaxValue || adapter.finalAttack?.Invoke(adjustedId, routed) == false)
                {
                    if (areaTargeted != null)
                        *areaTargeted = false;
                    return false;
                }
                targetId = routed;
            }
            catch (Exception error) { adapter.Warn(error); }
        }

        return original(manager, type, actionId, targetId, extraParam, mode, routeId, areaTargeted);
    }

    private static bool IsAutomaticWrathCall()
    {
        foreach (var frame in new StackTrace(false).GetFrames())
        {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            var automatic = (type?.FullName, method?.Name) switch
            {
                ("WrathCombo.AutoRotation.AutoRotationController+AutoRotationHelper", "ExecuteST" or "ExecuteAoE") => true,
                ("WrathCombo.AutoRotation.AutoRotationController", "Run" or "HandleTankbuster" or "HandleRaidwide" or
                    "PreEmptiveHot" or "PreEmptiveShield" or "RezParty" or "CleanseParty" or "UpdateKardiaTarget") => true,
                _ => false,
            };
            if (automatic && Supports(type!.Assembly))
                return true;
        }
        return false;
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "暂时无法协调 WrathCombo 自动技能的最终目标。");
    }

    private void RemovePatch()
    {
        patch?.Remove();
        patch = null;
        resolvedAction = null;
    }

    public void Dispose()
    {
        Release();
        try { RemovePatch(); }
        catch (Exception error) { Warn(error); }
    }
}

internal sealed class TargetHarmonyPatch(MethodInfo target, MethodInfo callback, string owner)
{
    private static readonly Guid HarmonyModule = new("dc2e7251-4b84-4883-90eb-eb05a041522c");
    private (object Harmony, MethodInfo Unpatch)? binding;

    internal Assembly Assembly => target.DeclaringType!.Assembly;
    internal bool Installed { get; private set; }

    internal static Assembly GetAssembly() => AssemblyLoadContext.Default.Assemblies.Single(
        assembly => assembly.GetName().Name == "0Harmony" && assembly.ManifestModule.ModuleVersionId == HarmonyModule);

    internal void Install(bool asTranspiler = false)
    {
        var assembly = BossTargetPriorityAdapter.LoadVerifiedHarmony();

        var harmonyType = assembly.GetType("HarmonyLib.Harmony", throwOnError: true)!;
        var methodType = assembly.GetType("HarmonyLib.HarmonyMethod", throwOnError: true)!;
        var harmony = Activator.CreateInstance(harmonyType, owner)!;
        var unpatch = harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!;
        var install = harmonyType.GetMethod("Patch", [typeof(MethodBase), methodType, methodType, methodType, methodType])!;
        var patchMethod = Activator.CreateInstance(methodType, callback);
        binding = (harmony, unpatch);
        try
        {
            install.Invoke(harmony, [target, asTranspiler ? null : patchMethod, null, asTranspiler ? patchMethod : null, null]);
            Installed = true;
        }
        catch
        {
            Remove();
            throw;
        }
    }

    internal void Remove()
    {
        Installed = false;
        if (binding is not { } current)
            return;
        current.Unpatch.Invoke(current.Harmony, [target, callback]);
        binding = null;
    }
}
