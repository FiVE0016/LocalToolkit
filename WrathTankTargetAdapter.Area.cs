using System.Reflection;
using System.Reflection.Emit;
using Dalamud.Game.ClientState.Objects.Types;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private static void RewriteWrathAreaEntry(TankTargetInstructions code, object[] original, MethodBase method,
        ILGenerator generator)
    {
        var selection = Array.FindIndex(original, instruction =>
            code.Calls(instruction, AutoRotationControllerName + "+DPSTargeting", "get_BaseSelection"));
        if (selection < 2 || code.GetOpcode(original[selection - 1]) != OpCodes.Ret ||
            code.GetOpcode(original[selection - 2]) != OpCodes.Ldc_I4_1)
            throw UnexpectedTankTargetInstructions(method);

        var anchor = original[selection];
        var resume = generator.DefineLabel();
        code.InsertBefore(anchor,
        [
            .. LoadHealFlag(code, method),
            code.New(OpCodes.Brtrue, resume),
            code.New(OpCodes.Ldarg_0),
            code.New(OpCodes.Call, TankCallback(nameof(ShouldYieldWrathArea))),
            code.New(OpCodes.Brfalse, resume),
            code.New(OpCodes.Ldc_I4_0),
            code.New(OpCodes.Ret),
        ]);
        code.GetLabels(anchor).Add(resume);
    }

    private static void RewriteWrathAreaLock(TankTargetInstructions code, object[] original, MethodBase method)
    {
        var areaLock = Array.FindIndex(original, instruction =>
            code.Calls(instruction, AutoRotationControllerName, "get_LockedAoE"));
        if (areaLock < 1 || areaLock + 1 >= original.Length || code.GetOpcode(original[areaLock - 1]) != OpCodes.Brtrue_S ||
            code.GetOpcode(original[areaLock + 1]) != OpCodes.Brtrue)
            throw UnexpectedTankTargetInstructions(method);

        // ProcessAutoActions only visits actions whose healing flag matches its canHeal argument.
        code.InsertBefore(original[areaLock + 1],
        [
            code.New(OpCodes.Ldarg_1),
            code.New(OpCodes.Call, TankCallback(nameof(KeepWrathAreaLock))),
        ]);
    }

    private static void RewriteWrathSingleTargetAfterResolution(TankTargetInstructions code, object[] original,
        MethodBase method, ILGenerator generator)
    {
        var resolved = Array.FindIndex(original, instruction =>
            code.Calls(instruction, "WrathCombo.Extensions.GameObjectExtensions", "GetBattleChara"));
        if (resolved < 2 || resolved + 2 >= original.Length ||
            code.GetOpcode(original[resolved - 1]) != OpCodes.Ldloc_3 ||
            code.GetOpcode(original[resolved - 2]) != OpCodes.Brfalse_S ||
            code.GetOpcode(original[resolved + 1]) != OpCodes.Stloc_1 ||
            code.GetOpcode(original[resolved + 2]) != OpCodes.Ldloc_1)
            throw UnexpectedTankTargetInstructions(method);

        var anchor = original[resolved + 2];
        var resume = generator.DefineLabel();
        code.InsertBefore(anchor,
        [
            .. LoadHealFlag(code, method),
            code.New(OpCodes.Brtrue, resume),
            code.New(OpCodes.Ldarg_0),
            code.New(OpCodes.Ldloca_S, (byte)1),
            code.New(OpCodes.Ldloca_S, (byte)3),
            code.New(OpCodes.Ldloca_S, (byte)4),
            code.New(OpCodes.Call, TankCallback(nameof(RestoreWrathSingleTargetAfterResolution))),
        ]);
        code.GetLabels(anchor).Add(resume);
    }

    private static void RestoreWrathSingleTargetAfterResolution(Enum mode, ref IBattleChara? current,
        ref ulong targetId, ref bool redirected)
    {
        if (!redirected || !IsDpsMode(mode) || Enemy(current) == null ||
            GetWrathManualSingleTarget() is not { } locked || targetId == locked.GameObjectId)
            return;
        current = locked;
        targetId = locked.GameObjectId;
        redirected = false;
    }

    private static void RewriteWrathTwoEnemyUseAction(TankTargetInstructions code, object[] original, MethodBase method)
    {
        var calls = original.Where(instruction => code.Calls(instruction,
            "FFXIVClientStructs.FFXIV.Client.Game.ActionManager", "UseAction")).ToArray();
        if (calls.Length != 2)
            throw UnexpectedTankTargetInstructions(method);

        var action = calls[^1];
        code.InsertBefore(action, [code.New(OpCodes.Ldarg_0), code.New(OpCodes.Ldloc_S, (byte)6)]);
        code.ReplaceCall(action, TankCallback(nameof(UseWrathTwoEnemyAction)));
    }

    private static void RewriteWrathTwoEnemyRetarget(TankTargetInstructions code, object[] original, MethodBase method,
        ILGenerator generator)
    {
        if (code.GetOpcode(original[^3]) != OpCodes.Stind_I8 || code.GetOpcode(original[^2]) != OpCodes.Ldc_I4_1 ||
            code.GetOpcode(original[^1]) != OpCodes.Ret)
            throw UnexpectedTankTargetInstructions(method);

        var requested = generator.DeclareLocal(typeof(ulong));
        code.InsertBefore(original[0], [code.New(OpCodes.Ldarg_1), code.New(OpCodes.Ldind_I8), code.New(OpCodes.Stloc, requested)]);
        code.InsertBefore(original[^2],
        [
            code.New(OpCodes.Ldarg_0),
            code.New(OpCodes.Ldloc, requested),
            code.New(OpCodes.Ldarg_1),
            code.New(OpCodes.Call, TankCallback(nameof(KeepWrathTwoEnemyAttack))),
            code.New(OpCodes.Ret),
        ]);
    }

    private static bool ShouldYieldWrathArea(Enum mode) =>
        IsDpsMode(mode) && (GetWrathManualSingleTarget() != null ||
                            Volatile.Read(ref active)?.HasTwoEnemySelection(mode) == true);

    private static bool KeepWrathAreaLock(bool areaLocked, bool healing) =>
        areaLocked && (healing || (GetWrathManualSingleTarget() == null &&
            Volatile.Read(ref active)?.HasTwoEnemySelection(null) != true));

    private static IBattleChara? GetWrathManualSingleTarget()
    {
        var adapter = Volatile.Read(ref active);
        if (adapter?.ManualSingleTargetOnly != true || adapter.disposed || !adapter.framework.IsInFrameworkUpdateThread)
            return null;

        try
        {
            if (!adapter.IsPvE() || adapter.objects.LocalPlayer is not { IsDead: false } ||
                adapter.borrowedTarget?.Invoke() == true || adapter.automationPaused())
                return null;

            var locked = adapter.manualLock?.Invoke() ?? 0;
            if (locked == 0 || Enemy(adapter.objects.SearchById(locked)) is not { } enemy || adapter.SkipFloor(enemy))
                return null;
            return enemy;
        }
        catch (Exception error) { adapter.Warn(error); return null; }
    }
}
