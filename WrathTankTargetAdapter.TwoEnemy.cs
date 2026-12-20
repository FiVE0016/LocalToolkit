using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private const long TwoEnemyPollInterval = 125;
    private const long TwoEnemyObservationTimeout = 1_000;
    [ThreadStatic]
    private static TwoEnemyAttack? twoEnemyAttack;

    private readonly TwoEnemySingleTarget twoEnemySelection = new();
    private TwoEnemySingleTargetMode twoEnemyObservedMode;
    private ulong twoEnemyPlayer;
    private uint twoEnemyTerritory;
    private long nextTwoEnemyObservation;
    private long twoEnemyObservedAt;
    private ulong twoEnemyPrimary;
    private ulong twoEnemySecondary;

    internal TwoEnemySingleTargetMode TwoEnemyMode => preferences.Current.WrathTwoEnemySingleTarget;

    internal void SetTwoEnemyMode(TwoEnemySingleTargetMode mode) =>
        SaveSetting(config => config.WrathTwoEnemySingleTarget = mode, resetTwoEnemy: true);

    private static void ObserveWrathTwoEnemies(bool autorotationEnabled)
    {
        var adapter = Volatile.Read(ref active);
        if (adapter == null || !adapter.framework.IsInFrameworkUpdateThread)
            return;

        try
        {
            if (!autorotationEnabled || adapter.TwoEnemyMode == TwoEnemySingleTargetMode.Off ||
                adapter.wrath is not { } binding || !adapter.CanObserveTwoEnemies() ||
                binding.ReadDpsMode() is not { } mode || !IsAutomatic(mode))
            {
                adapter.ResetTwoEnemySelection();
                return;
            }
            var now = Environment.TickCount64;
            if (now < adapter.nextTwoEnemyObservation)
                return;
            adapter.nextTwoEnemyObservation = now + TwoEnemyPollInterval;
            adapter.ObserveTwoEnemies(binding, now);
        }
        catch (Exception error)
        {
            adapter.ResetTwoEnemySelection();
            adapter.Warn(error);
        }
    }

    private bool CanObserveTwoEnemies() => !disposed && framework.IsInFrameworkUpdateThread && IsPvE() &&
        borrowedTarget?.Invoke() != true && !protectedTarget() && manualLock?.Invoke() is null or 0 && !automationPaused();

    private unsafe void ObserveTwoEnemies(WrathSelection binding, long now)
    {
        if (objects.LocalPlayer is not { Address: not 0, IsDead: false, ClassJob.IsValid: true } player)
        {
            ResetTwoEnemySelection();
            return;
        }

        var territory = client.TerritoryType;
        if (twoEnemyPlayer != player.GameObjectId || twoEnemyTerritory != territory ||
            now - twoEnemyObservedAt > TwoEnemyObservationTimeout)
            ResetTwoEnemySelection();

        // BaseSelection has already applied Wrath's visibility, invulnerability and priority filters.
        var candidates = binding.Candidates();
        if (candidates is ICollection<IBattleChara> { Count: not 2 })
        {
            ResetTwoEnemySelection();
            return;
        }

        var tank = player.ClassJob.Value.Role == 1;
        var ui = tank ? UIState.Instance() : null;
        Span<TwoEnemyCandidate> pair = stackalloc TwoEnemyCandidate[2];
        var count = 0;
        foreach (var candidate in candidates)
        {
            if (count == pair.Length || Enemy(candidate) == null || SkipFloor(candidate) ||
                (tank && !ClearlyTanking(candidate, player, ui)))
            {
                ResetTwoEnemySelection();
                return;
            }
            pair[count++] = new(candidate.GameObjectId, binding.Distance(candidate, player), candidate.CurrentHp);
        }

        twoEnemyPlayer = player.GameObjectId;
        twoEnemyTerritory = territory;
        twoEnemyObservedAt = now;
        twoEnemyObservedMode = TwoEnemyMode;
        twoEnemyPrimary = twoEnemySelection.Observe(now, territory, twoEnemyObservedMode, pair[..count]);
        twoEnemySecondary = twoEnemyPrimary == 0 ? 0 :
            twoEnemyPrimary == pair[0].Id ? pair[1].Id : pair[0].Id;
    }

    private static unsafe bool ClearlyTanking(IBattleChara enemy, IBattleChara player, UIState* ui)
    {
        if ((enemy.StatusFlags & StatusFlags.InCombat) == 0 || enemy.TargetObjectId != player.GameObjectId ||
            ReadLocalEnmity(enemy.EntityId, ui) != 100)
            return false;
        var selectedLeader = ReadSelectedEnmityLeader(enemy.EntityId, ui);
        return selectedLeader == null || selectedLeader == player.EntityId;
    }

    private bool HasTwoEnemySelection(Enum? mode)
    {
        if (twoEnemyPrimary == 0 || (mode != null && !IsAutomatic(mode)))
            return false;
        try
        {
            return twoEnemyObservedMode == TwoEnemyMode &&
                Environment.TickCount64 - twoEnemyObservedAt <= TwoEnemyObservationTimeout &&
                CanObserveTwoEnemies() && client.TerritoryType == twoEnemyTerritory &&
                objects.LocalPlayer is { IsDead: false } player && player.GameObjectId == twoEnemyPlayer &&
                !SkipFloor(objects.SearchById(twoEnemyPrimary)) && !SkipFloor(objects.SearchById(twoEnemySecondary));
        }
        catch (Exception error) { Warn(error); return false; }
    }

    private bool IsTwoEnemyMember(ulong id) => id == twoEnemyPrimary || id == twoEnemySecondary;

    private unsafe bool TryChooseTwoEnemyTarget(Enum mode, uint actionId, IBattleChara? current, bool explicitTarget,
        out IBattleChara selected)
    {
        selected = null!;
        if (!HasTwoEnemySelection(mode) || !HostileAction(actionId) || wrath is not { } binding ||
            objects.LocalPlayer is not { Address: not 0 } player ||
            (current != null && (Enemy(current) == null || (explicitTarget && !IsTwoEnemyMember(current.GameObjectId)))))
            return false;

        var range = ActionManager.GetActionRange(actionId);
        if (CanUse(twoEnemyPrimary, out selected))
            return true;
        if (current != null && IsTwoEnemyMember(current.GameObjectId) && CanUse(current.GameObjectId, out selected))
            return true;
        return CanUse(twoEnemySecondary, out selected);

        bool CanUse(ulong id, out IBattleChara enemy)
        {
            enemy = null!;
            if (Enemy(objects.SearchById(id)) is not { } target || binding.Invincible(target) ||
                !binding.HasLineOfSight(target))
                return false;
            var distance = binding.Distance(target, player);
            if (!float.IsFinite(distance) ||
                !CanReach(actionId, range, distance, (GameObject*)player.Address, (GameObject*)target.Address))
                return false;
            enemy = target;
            return true;
        }
    }

    private void ResetTwoEnemySelection()
    {
        twoEnemySelection.Reset();
        twoEnemyPrimary = twoEnemySecondary = twoEnemyPlayer = 0;
    }

    private static unsafe bool UseWrathTwoEnemyAction(ActionManager* manager, ActionType type, uint actionId,
        ulong targetId, uint extraParam, ActionManager.UseActionMode mode, uint comboRouteId, bool* areaTargeted,
        Enum rotationMode, uint resolvedAction)
    {
        var prior = twoEnemyAttack;
        var adapter = Volatile.Read(ref active);
        twoEnemyAttack = null;
        try
        {
            if (adapter != null && type == ActionType.Action && adapter.HasTwoEnemySelection(rotationMode) &&
                adapter.IsTwoEnemyMember(targetId) && adapter.HostileAction(resolvedAction))
                twoEnemyAttack = new(actionId, targetId,
                    targetId == adapter.twoEnemyPrimary ? adapter.twoEnemySecondary : adapter.twoEnemyPrimary);
        }
        catch (Exception error) { adapter?.Warn(error); }

        try { return manager->UseAction(type, actionId, targetId, extraParam, mode, comboRouteId, areaTargeted); }
        finally { twoEnemyAttack = prior; }
    }

    private static bool KeepWrathTwoEnemyAttack(uint actionId, ulong requested, ref ulong resolved)
    {
        if (LocalToolkit.PartySupport.KeepAllianceTarget(actionId, requested, ref resolved)) return false;
        if (twoEnemyAttack is not { } attack || attack.Action != actionId ||
            attack.Target != requested || attack.Other != resolved)
            return true;
        resolved = requested;
        return false;
    }

    private readonly record struct TwoEnemyAttack(uint Action, ulong Target, ulong Other);
}
