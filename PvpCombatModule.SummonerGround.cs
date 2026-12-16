using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Smn = LocalToolkit.PvpSummonerPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly PvpRestWindow cometWindow = new(), summonerStand = new();
    private uint previousCometHp;
    private int summonerDragons, summonerBirds, summonerComets;
    private long nextSummonerCheck;

    private bool SummonerStationary()
    {
        var map = AgentMap.Instance();
        return map != null && !map->IsPlayerMoving && !condition[ConditionFlag.Jumping] &&
            !condition[ConditionFlag.Jumping61];
    }

    // Sample through casts and animation locks. A gap in updates, forced
    // displacement, manual input or even a small HP loss restarts the second.
    private void SampleSummonerMovement(IPlayerCharacter player, long now, bool enabled, bool comet)
    {
        var still = enabled && SummonerStationary();
        if (!still) summonerStand.Reset();
        else summonerStand.Ready(now, player.Position, false, false);
        if (!still || !comet || player.CurrentHp < previousCometHp)
            cometWindow.Reset();
        else cometWindow.Ready(now, player.Position, false, false);
        previousCometHp = still && comet ? player.CurrentHp : 0;
    }

    private static bool SummonerLimitFull(ReadOnlySpan<uint> self)
    {
        if (LimitBreakController.Addresses.Instance.Value == 0 ||
            ActionManager.MemberFunctionPointers.GetExtraParamForSummonAction == null) return false;
        var gauge = LimitBreakController.Instance();
        return gauge != null && Smn.LimitReady(gauge->CurrentUnits, gauge->BarUnits, self);
    }

    private bool CometReady(ActionManager* manager, IPlayerCharacter player, uint zoneUse) =>
        Preferences.Current.PvpSummonerComet && Preferences.Current.PvpAutoRole &&
        zoneUse is 18 or 39 && cometWindow.ElapsedMs >= 1000 && SummonerStationary() &&
        ActionManager.MemberFunctionPointers.ClassifyTarget != null &&
        ActionManager.MemberFunctionPointers.GetRecastGroupDetail != null &&
        Smn.CanComet(zoneUse, manager->GetAdjustedActionId(PvpAbilityPolicy.RoleSlot), GcdRemaining(manager),
            player.CurrentHp, player.MaxHp, !burst.Threatened);

    private static bool SummonerGroundRow(Skill row)
    {
        if (!row.IsPvP || !row.TargetArea || row.AffectsPosition || row.Range != 30) return false;
        return row.RowId switch
        {
            Smn.Bahamut or Smn.Phoenix => row.ClassJob.RowId == Smn.Job && row.ActionCategory.RowId == 15 &&
                row.EffectRange == 15 && row.CastType == 7 && row.Cast100ms == 0,
            Smn.Comet => row.IsRoleAction && row.ClassJobCategory.RowId == 89 &&
                MatchesRole(row.ClassJobCategory.Value, Smn.Job) && row.ActionCategory.RowId == 2 &&
                row.EffectRange == 10 && row.Cast100ms == 25 && row.AdditionalCooldownGroup == 58,
            _ => false,
        };
    }

    private bool TrySummonerGround(ActionManager* manager, IPlayerCharacter player, ulong visible, long now)
    {
        if (!client.IsPvPExcludingDen || client.TerritoryType == PvpTargetPolicy.Den ||
            now < nextSummonerCheck || !AllSkills && resolver == null ||
            ActionManager.MemberFunctionPointers.UseActionLocation == null) return false;
        var config = Preferences.Current;
        Span<uint> own = stackalloc uint[64];
        var self = own[..CopyStatuses(player, own)];
        var limit = config.PvpSummonerLimit && !PvpAbilityPolicy.Low(player.CurrentHp, player.MaxHp, 20) &&
            now >= nextSupplement.GetValueOrDefault(Smn.Bahamut) &&
            SummonerLimitFull(self);
        if (!limit && (cometWindow.ElapsedMs < 1000 || now < nextSupplement.GetValueOrDefault(Smn.Comet)))
            return false;
        if (data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(client.TerritoryType)
            is not { IsPvpZone: true } zone) return false;
        var use = zone.TerritoryIntendedUse.RowId;
        var large = use is 18 or 39;
        var comet = now >= nextSupplement.GetValueOrDefault(Smn.Comet) && CometReady(manager, player, use) &&
            manager->GetActionStatus(ActionType.Action, Smn.Comet) == 0;
        if (!limit && !comet) return false;
        nextSummonerCheck = now + 300;

        var origin = player.Position;
        Span<Vector3> foes = stackalloc Vector3[48], wounded = stackalloc Vector3[8];
        Span<uint> effects = stackalloc uint[64], members = stackalloc uint[8];
        var count = 0;
        Span<ulong> foeIds = stackalloc ulong[foes.Length];
        Span<Vector3> priority = stackalloc Vector3[48];
        var urgent = 0;
        var injured = 0;
        var targeting = 0;
        var team = 0;
        if (limit)
        {
            if (Smn.NeedsPhoenix(player.CurrentHp, player.MaxHp, self)) wounded[injured++] = origin;
            for (var i = 0; i < Math.Min(8, party.Length); ++i)
                if (party[i] is { EntityId: > 0 and not 0xE0000000 } member) members[team++] = member.EntityId;
        }
        IPlayerCharacter? nearby = null;
        var nearest = float.PositiveInfinity;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsDead: false, CurrentHp: > 0, Address: not 0 } pc ||
                pc.GameObjectId is 0 or 0xE0000000 || pc.GameObjectId == player.GameObjectId) continue;
            var pos = pc.Position;
            var distance = Vector3.DistanceSquared(origin, pos);
            if (!(distance <= 45 * 45)) continue;
            if (members[..team].Contains(pc.EntityId))
            {
                if (pc.IsTargetable && injured < wounded.Length &&
                    Smn.NeedsPhoenix(pc.CurrentHp, pc.MaxHp, effects[..CopyStatuses(pc, effects)]))
                    wounded[injured++] = pos;
                continue;
            }
            // An untargetable or guarding opponent is still a threat to a
            // caster committed to a non-cancellable 2.5 second spell.
            if (comet && distance <= 30 * 30 &&
                ActionManager.ClassifyTarget((Character*)pc.Address) == ActionManager.TargetCategory.Enemy &&
                (distance <= 12 * 12 || pc.TargetObjectId == player.GameObjectId && ++targeting >= 2))
                comet = false;
            if (!pc.IsTargetable || count == foes.Length ||
                !ActionManager.CanUseActionOnTarget(Smn.Ruin, (GameObject*)pc.Address)) continue;
            var statuses = effects[..CopyStatuses(pc, effects)];
            // Comet may finish a guarded opponent. Summons and their delayed
            // pet damage still cannot use that exception at submission time.
            var cometFinish = comet && config.PvpAvoidGuarded && PvpGuardPolicy.Guarded(statuses) &&
                !PvpGuardPolicy.Skip(true, Smn.Comet, pc.CurrentHp, pc.MaxHp, pc.ShieldPercentage,
                    statuses, self, client.TerritoryType);
            if (Smn.Protected(statuses) && !cometFinish || PvpMitigation.DamageTaken(Smn.Ruin, statuses, self) <= 0)
                continue;
            foeIds[count] = pc.GameObjectId;
            foes[count++] = pos;
            if (limit && config.PvpSmartLimit && Awareness.Active &&
                (FocusVotes(pc.EntityId, now) >= 2 || Awareness.Exposed(pc.EntityId)))
                priority[urgent++] = pos;
            if (distance < nearest) { nearest = distance; nearby = pc; }
        }
        if (nearby == null || !limit && !comet) return false;
        var plan = Smn.PickGround(origin, foes[..count], wounded[..injured], large, limit, comet, priority[..urgent]);
        var id = plan.Action;
        if (id == 0 || data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not { } row || !SummonerGroundRow(row) ||
            !TryPvpGround(origin, plan.Point, 30, out var point)) return false;
        var covered = Smn.Covered(id, point, id == Smn.Phoenix ? wounded[..injured] : foes[..count], out _);
        if (covered < Smn.Required(id, large) || !AllSkills && !Smn.Recommendation(resolver!.Recommend(nearby)) ||
            manager->GetAdjustedActionId(id) != id || manager->GetActionStatus(ActionType.Action, id) != 0 ||
            (id == Smn.Comet ? !CometReady(manager, player, use) : !SummonerLimitFull(self))) return false;
        if (!RotationEnabled || manager->AnimationLock > 0 || manager->ActionQueued ||
            manager->AreaTargetingActionId != 0 || visibleTarget() != visible || hasSoftTarget() ||
            now < holdUntil || player.IsCasting || player.IsDead || player.ClassJob.RowId != Smn.Job) return true;
        if (id != Smn.Phoenix && config.PvpAvoidGuarded)
        {
            // Validate the actual pack at the chosen point, not just the closest Wrath probe.
            var valid = 0;
            for (var i = 0; i < count; ++i)
                if (Smn.Covered(id, point, foes.Slice(i, 1), out _) > 0 && GuardAllowsAction(id, foeIds[i]))
                    ++valid;
            if (valid < Smn.Required(id, large)) return false;
        }

        submitting = true;
        try
        {
            // Both summons share one gauge. Back off both on a failed placement
            // without holding ordinary attacks or opening a manual ground cursor.
            nextSupplement[id == Smn.Comet ? Smn.Comet : Smn.Bahamut] = now + 3000;
            nextTick = now + 200;
            var extra = id == Smn.Comet ? 0u : ActionManager.GetExtraParamForSummonAction(id);
            var before = manager->LastUsedActionSequence;
            if (!RecordAttempt(manager, id, now, before,
                manager->UseActionLocation(ActionType.Action, id, 0xE0000000UL, &point, extra, 0)))
            {
                state = $"「{row.Name}」落点未被接受，继续普通循环。";
                log.Information("[PvP] 召唤师地面技能 {Action} 提交未被接受。", id);
                return true;
            }
            if (id == Smn.Phoenix) ++summonerBirds;
            else if (id == Smn.Bahamut) ++summonerDragons;
            else ++summonerComets;
            lastCast = now;
            ++submitted;
            ++supplements;
            sprintWindow.Reset();
            state = $"自动循环中，已提交「{row.Name}」。";
            log.Information("[PvP] 召唤师自动提交 {Action}，预计覆盖 {Count} 人。", id, covered);
            return true;
        }
        finally { submitting = false; }
    }
}
