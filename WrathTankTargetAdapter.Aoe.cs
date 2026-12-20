using System.Reflection.Emit;
using Dalamud.Game.ClientState.Objects.Types;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private AreaSample areaSample;

    // Observe Wrath's own choice, including the case where too few enemies are currently in
    // range to start an AoE. Never run the combo a second time or change its return values.
    private static void AddAreaObservers(TankTargetInstructions code, object[] instructions, ILGenerator generator, int combo)
    {
        var count = Array.FindIndex(instructions, i => code.Calls(i, ComboFunctionsName, "NumberOfEnemiesInRange"));
        var minimum = Array.FindIndex(instructions, i => code.CallsVirtual(i,
            "WrathCombo.AutoRotation.DPSSettingsIPCWrapper", "get_DPSAoETargets"));
        // An unknown layout disables the optional observer only.
        if (count < 2 || minimum <= count || minimum + 2 >= combo ||
            !code.UsesLocal(instructions[count - 2], OpCodes.Ldloc_S, 4) ||
            code.GetOpcode(instructions[count - 1]) != OpCodes.Ldc_I4_1 ||
            !code.UsesLocal(instructions[minimum + 1], OpCodes.Stloc_S, 28) ||
            !code.UsesLocal(instructions[minimum + 2], OpCodes.Ldloca_S, 28)) return;
        var action = generator.DeclareLocal(typeof(uint));
        code.InsertBefore(instructions[count - 2], [code.New(OpCodes.Dup), code.New(OpCodes.Stloc, action)]);
        code.InsertBefore(instructions[minimum + 2],
        [
            code.New(OpCodes.Ldloc, action), code.New(OpCodes.Ldloc_S, (byte)4),
            code.New(OpCodes.Ldloc_S, (byte)28), code.New(OpCodes.Call, TankCallback(nameof(ObserveAreaCandidate))),
        ]);
        code.InsertBefore(instructions[combo + 3],
        [
            code.New(OpCodes.Ldloc_S, (byte)16), code.New(OpCodes.Ldloc_S, (byte)4),
            code.New(OpCodes.Call, TankCallback(nameof(ObserveAreaResolved))),
        ]);
    }

    private static void ObserveAreaCandidate(uint action, IBattleChara? target, int? minimum) =>
        ObserveArea(action, target, minimum, false);

    private static void ObserveAreaResolved(uint action, IBattleChara? target) =>
        ObserveArea(action, target, null, true);

    private static void ObserveArea(uint action, IBattleChara? target, int? minimum, bool resolved)
    {
        var adapter = Volatile.Read(ref active);
        if (adapter == null || adapter.disposed || !adapter.preferences.Current.AutoAoePosition) return;
        try
        {
            if (!adapter.framework.IsInFrameworkUpdateThread) return;
            var now = Environment.TickCount64;
            var previous = adapter.areaSample;
            if (adapter.objects.LocalPlayer is not { IsDead: false } player ||
                Enemy(target) is not { } enemy || !adapter.IsPvE() || adapter.SkipFloor(enemy))
            {
                adapter.areaSample = default;
                return;
            }
            var territory = adapter.client.TerritoryType;
            var job = player.ClassJob.RowId;
            var id = player.GameObjectId;
            if (resolved)
            {
                // The locked branch may skip the count check. Do not revive an old decision.
                if (!previous.Fresh(now, id, territory, job)) return;
                minimum = previous.Minimum;
                // A weave does not determine the footprint of the next weaponskill/spell.
                if (adapter.data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(action)
                        ?.ActionCategory.RowId is not (2 or 3)) return;
            }
            adapter.areaSample = minimum is > 0 and < 50
                ? new(now, id, territory, job, action, enemy.GameObjectId, minimum.Value)
                : default;
        }
        catch (Exception error)
        {
            adapter.areaSample = default;
            adapter.Warn(error);
        }
    }

    internal AreaSample AreaChoice
    {
        get
        {
            // Respect the existing two-enemy timer and tank enmity checks, not just the setting.
            if (HasTwoEnemySelection(null) || (areaSample.Target != 0 && framework.IsInFrameworkUpdateThread &&
                SkipFloor(objects.SearchById(areaSample.Target))))
                areaSample = default;
            return areaSample;
        }
    }
    internal void ClearAreaChoice() => areaSample = default;

    internal void ReadAreaCandidates(HashSet<ulong> candidates)
    {
        candidates.Clear();
        if (wrath == null) return;
        // This is the normal BaseSelection query, outside any temporary LOS fallback.
        foreach (var item in wrath.Candidates())
            if (Enemy(item) is { } enemy && !SkipFloor(enemy))
                candidates.Add(enemy.GameObjectId);
    }
}
