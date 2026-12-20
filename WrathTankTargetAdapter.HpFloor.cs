using System.Threading.Channels;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

// The effect hook only copies scalar data. Do all game object access on the framework thread.
internal sealed class FloorHits
{
    internal readonly record struct Hit(uint Source, ulong Target, uint Sequence, long At);
    private readonly Channel<Hit> queue = Channel.CreateBounded<Hit>(256);
    internal volatile bool Watching;
    internal void Push(uint source, ulong target, uint sequence, long now) =>
        queue.Writer.TryWrite(new(source, target, sequence, now));
    internal bool Pop(out Hit hit) => queue.Reader.TryRead(out hit);
}

internal sealed partial class WrathTankTargetAdapter
{
    private const uint Provoke = 7533;
    private readonly PveHpFloor floor = new();
    private (uint Territory, ulong Player) floorScope;
    private long nextFloorCheck, nextProvoke;
    private ulong provoking;
    private int lastFloorCount;
    private LostThreat lostThreat;
    internal FloorHits FloorHits { get; } = new();
    internal bool FloorEnabled => preferences.Current.SkipHpFloorTargets;
    internal int FloorCount => lastFloorCount;
    internal void SetFloor(bool value) => SaveSetting(config => config.SkipHpFloorTargets = value);

    private void ClearFloor()
    {
        FloorHits.Watching = false;
        floor.Reset();
        floorScope = default;
        nextFloorCheck = nextProvoke = lastFloorCount = 0;
        lostThreat = default;
        while (FloorHits.Pop(out _)) { }
    }

    private void UpdateFloor(bool ready)
    {
        if (!ready || !FloorEnabled || !IsPvE() || !condition[ConditionFlag.InCombat] ||
            objects.LocalPlayer is not { IsDead: false } player)
        {
            if (FloorHits.Watching) ClearFloor();
            return;
        }
        var scope = (client.TerritoryType, player.GameObjectId);
        if (floorScope != scope)
        {
            ClearFloor();
            floorScope = scope;
            FloorHits.Watching = true;
        }

        var now = Environment.TickCount64;
        if (now < nextFloorCheck) return;
        nextFloorCheck = now + 100;
        while (FloorHits.Pop(out var hit))
        {
            if (now - hit.At > 500 || (hit.Source != player.EntityId &&
                objects.SearchByEntityId(hit.Source) is not IPlayerCharacter) ||
                ReadFloor(hit.Target) is not { } sample) continue;
            floor.Hit(hit.Target, sample, hit.Sequence, hit.At);
        }
        floor.Refresh(now, ReadFloor);
        if (lastFloorCount == floor.Locked.Count) return;
        lastFloorCount = floor.Locked.Count;
        nextInvincibleCheck = 0;
        ResetTwoEnemySelection();
        log.Information("[锁血目标] 当前跳过 {Count} 个血量持续不变的敌人。", lastFloorCount);
    }

    private static FloorSample? SampleFloor(IBattleNpc enemy) =>
        enemy is { Address: not 0, IsDead: false, IsTargetable: true } &&
        (enemy.StatusFlags & (StatusFlags.Hostile | StatusFlags.InCombat)) == (StatusFlags.Hostile | StatusFlags.InCombat) &&
        PveHpFloor.Eligible(enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage, enemy.NameId == PvpTargetPolicy.Dummy)
            ? new(enemy.BaseId, enemy.NameId, enemy.ObjectIndex, enemy.MaxHp, enemy.CurrentHp) : null;

    private FloorSample? ReadFloor(ulong id) => objects.SearchById(id) is IBattleNpc enemy ? SampleFloor(enemy) : null;

    internal bool ExcludeEnemy(ulong id) => FloorEnabled && framework.IsInFrameworkUpdateThread &&
        id is not (0 or GameDefaultActionTarget or NoActionTarget) && SkipFloor(objects.SearchById(id));

    private bool SkipFloor(IGameObject? target)
    {
        if (disposed || !FloorEnabled || !framework.IsInFrameworkUpdateThread || target is not IBattleNpc enemy)
            return false;
        try
        {
            if (enemy.Address == 0 || (enemy.StatusFlags & StatusFlags.Hostile) == 0 || !IsPvE()) return false;
            if (PveHpFloor.AtLimit(client.TerritoryType, enemy.BaseId, enemy.CurrentHp, enemy.MaxHp)) return true;
            return floor.Locked.Count != 0 && SampleFloor(enemy) is { } sample && floor.Matches(enemy.GameObjectId, sample);
        }
        catch (Exception error) { Warn(error); return false; }
    }

    private bool IsEnemyAction(uint action) =>
        data.GetExcelSheet<LuminaAction>().GetRowOrDefault(action) is { CanTargetHostile: true };

    // The CN sheet also labels several self-centred heals as magic. Check the target side
    // before applying a damage-only rule, and preserve Reprisal and other mitigation.
    private static bool IsOffensiveCircle(LuminaAction row) => row.RowId != 7535 && row is
            { IsPvP: false, CastType: 2, CanTargetSelf: true, CanTargetHostile: false, NeedToFaceTarget: true,
              AttackType.RowId: not 0 } && (row.Unknown4 == 1 || row.RowId == 3639);

    // Wrath counts objects in the skill's footprint separately from its normal DPS selection.
    private bool FloorInvalidatesArea(WrathSelection binding, uint action, IBattleChara? center, int minimum, bool selfOnly = false)
    {
        if (!FloorEnabled || !IsPvE() || binding.AreaTargets == null ||
            data.GetExcelSheet<LuminaAction>().GetRowOrDefault(action) is not { CastType: 2 or 3 or 4 } skill ||
            ((selfOnly || !skill.CanTargetHostile) && !IsOffensiveCircle(skill))) return false;
        var excluded = false;
        var usable = 0;
        foreach (var item in binding.AreaTargets(action, center, true))
        {
            if (SkipFloor(item)) excluded = true;
            else if (Enemy(item) != null && ++usable >= Math.Max(1, minimum)) return false;
        }
        return excluded;
    }

    private IEnumerable<ulong> FloorThreats()
    {
        foreach (var id in floor.Locked) yield return id;
        // Known cutoffs can be reached before any new damage receipts arrive.
        if (client.TerritoryType is not (887 or 1323)) yield break;
        foreach (var obj in objects)
            if (obj is IBattleNpc { IsDead: false, CurrentHp: > 0 } enemy &&
                !floor.Locked.Contains(enemy.GameObjectId) && SkipFloor(enemy))
                yield return enemy.GameObjectId;
    }

    // Only the confirmed loss of an engaged enemy to a non-tank merits a non-damaging Provoke.
    // Called inside Wrath's running PvE rotation, after its own skip checks.
    private unsafe bool TryProvokeFloor()
    {
        var now = Environment.TickCount64;
        if (now < nextProvoke) return false;
        if (!FloorEnabled || (floor.Locked.Count == 0 && client.TerritoryType is not (887 or 1323)) || !MayAssistCombat() ||
            !condition[ConditionFlag.InCombat] || protectedTarget() || targets?.SoftTarget != null ||
            objects.LocalPlayer is not { Address: not 0, IsDead: false, IsCasting: false } player ||
            !TankActions.TryGetStance(player.ClassJob.RowId, out var stance) || !TankActions.HasStance(player, stance))
        {
            lostThreat = default;
            return false;
        }
        nextProvoke = now + 200;
        if (ActionManager.MemberFunctionPointers.GetAdjustedActionId == null ||
            ActionManager.MemberFunctionPointers.GetActionStatus == null || ActionManager.MemberFunctionPointers.UseAction == null)
            return false;
        var ui = UIState.Instance();
        var manager = ActionManager.Instance();
        if (ui == null || manager == null || manager->GetAdjustedActionId(Provoke) != Provoke) return false;

        foreach (var id in FloorThreats())
        {
            if (Enemy(objects.SearchById(id)) is not { IsCasting: false } enemy || !SkipFloor(enemy) ||
                ReadLocalEnmity(enemy.EntityId, ui) is not (>= 0 and < 100) ||
                Rank(enemy, player, ui, false, true, MayHaveOtherPlayerTank(player), 0, now).Priority != 2) continue;
            if (!ActionManager.CanUseActionOnTarget(Provoke, (GameObject*)enemy.Address) ||
                ActionManager.GetActionInRangeOrLoS(Provoke, (GameObject*)player.Address, (GameObject*)enemy.Address) != 0) continue;
            if (!lostThreat.Sustained(id, enemy.TargetObjectId, now) || manager->ActionQueued ||
                manager->AnimationLock > 0 || manager->AreaTargetingActionId != 0 ||
                manager->GetActionStatus(ActionType.Action, Provoke, id) != 0) return false;
            nextProvoke = now + 1500;
            provoking = id;
            try
            {
                if (!manager->UseAction(ActionType.Action, Provoke, id)) return false;
                log.Information("[锁血目标] 非坦队友持续持有仇恨，已请求挑衅。");
                lostThreat = default;
                return true;
            }
            finally { provoking = 0; }
        }
        lostThreat = default;
        return false;
    }
}
