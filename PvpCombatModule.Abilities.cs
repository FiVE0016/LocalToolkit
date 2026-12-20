using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Skill = Lumina.Excel.Sheets.Action;
using Pld = LocalToolkit.PvpPaladinPolicy;
using static LocalToolkit.PvpAbilityPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly Dictionary<uint, long> nextSupplement = [];
    private readonly HashSet<uint> loggedSupplements = [];
    private readonly PvpSprintWindow sprintWindow = new();
    private bool probeObstructed;
    private int supplements;

    private static float GcdRemaining(ActionManager* manager)
    {
        if (ActionManager.MemberFunctionPointers.GetRecastGroupDetail == null) return 0;
        // Sheet group 58 (weaponskills and spells) is zero-based index 57.
        var gcd = manager->GetRecastGroupDetail(57);
        return gcd != null && gcd->IsActive ? Math.Max(0, gcd->Total - gcd->Elapsed) : 0;
    }

    // Survival casts do not require an enemy. Failed readiness checks fall
    // through, but a native UseAction attempt always consumes this tick.
    private bool TrySurvival(ActionManager* manager, IPlayerCharacter player, long now)
    {
        var config = Preferences.Current;
        Span<uint> storage = stackalloc uint[64];
        var statuses = storage[..CopyStatuses(player, storage)];
        var hp = player.CurrentHp;
        var max = player.MaxHp;
        if (config.PvpAutoPurify && NeedsPurify(player.CurrentMp, statuses) &&
            TrySupplement(manager, player, Purify, now)) return true;
        if (Incapacitated(statuses))
        {
            if (statsOwner != 0) diagnostics.Wait(RotationCheck.Control);
            state = "等待眩晕或诱惑解除。";
            return true;
        }
        var paladin = player.ClassJob.RowId == Pld.Job;
        var hallowed = paladin && statuses.Contains(Pld.Hallowed);
        if (paladin && !hallowed && TryPhalanx(manager, player, now, statuses)) return true;
        if (config.PvpAutoGuard && !hallowed && now >= stats.GuardReadyAt)
        {
            var regular = CanGuard(hp, max, config.PvpGuardThreshold, statuses);
            var predicted = config.PvpPredictGuard && Awareness.Active && Awareness.ShouldGuard;
            var early = !regular && (config.PvpBurstGuard && burst.Threatened || predicted) &&
                !PvpMitigation.IsInvulnerable(statuses) && GuardAllowed(statuses);
            if ((regular || early) && TrySupplement(manager, player, Guard, now, earlyGuard: early))
                return true;
        }
        if (config.PvpAutoRecuperate && CanHeal(hp, max, player.CurrentMp, config.PvpHealThreshold) &&
            !(player.ClassJob.RowId == PvpWarriorPolicy.Job && warriorTiming.DeferHeal(now, hp, max, burst.Threatened)) &&
            TrySupplement(manager, player, Recuperate, now)) return true;
        if (hallowed) return false;
        if (paladin && config.PvpAutoRole && client.IsPvPExcludingDen &&
            resolver?.PaladinEnabled() == true && resolver.RampartEnabled() &&
            resolver.RampartThreshold is > 0 and <= 100 &&
            Low(hp, max, resolver.RampartThreshold) && !statuses.Contains(4168u) &&
            manager->GetAdjustedActionId(RoleSlot) == Pld.Rampart &&
            TrySupplement(manager, player, Pld.Rampart, now)) return true;
        if (!config.PvpAutoAbilities || paladin && statuses.Contains(3026u)) return false;
        float earth = 0;
        if (statuses.Contains(3171u))
            foreach (var entry in player.StatusList)
                if (entry.StatusId == 3171) { earth = entry.RemainingTime; break; }
        var defense = JobDefense(player.ClassJob.RowId, hp, max, player.ShieldPercentage, statuses, earth);
        return defense != 0 && TrySupplement(manager, player, defense, now);
    }

    private bool TryOffense(ActionManager* manager, IPlayerCharacter player, Plan plan, ulong visible, long now)
    {
        var config = Preferences.Current;
        if (!Weave(GcdRemaining(manager))) return false;
        // Onslaught precedes Orogeny in Wrath's melee weave. The replacement
        // plan already verified a hostile in the 5y combo range (Orogeny: 6y).
        if (config.PvpAutoAbilities && plan.SkippedOnslaught && player.ClassJob.RowId == 21 &&
            !WarriorMovingOut(plan.Enemy, player.HitboxRadius, PvpWarriorPolicy.Orogeny) &&
            resolver?.AllowsOrogeny == true && TrySupplement(manager, player, 29080, now, contact: plan.Enemy)) return true;
        if (config.PvpAutoAbilities && player.ClassJob.RowId == 31 && plan.Action is 29405 or 29407)
        {
            Span<uint> storage = stackalloc uint[64];
            if (BoostTool(plan.Action, storage[..CopyStatuses(player, storage)]) &&
                TrySupplement(manager, player, 29414, now)) return true;
        }
        if (!config.PvpAutoRole || client.TerritoryType == PvpTargetPolicy.Den) return false;
        var action = manager->GetAdjustedActionId(RoleSlot);
        if (action is RoleSlot or SpeedStar or 0 or >= PvpTargetPolicy.SingleTarget ||
            action == plan.Action || data.GetExcelSheet<Skill>().GetRowOrDefault(action) is not { IsRoleAction: true } row ||
            !MatchesRole(row.ClassJobCategory.Value, player.ClassJob.RowId)) return false;
        if (player.ClassJob.RowId is Pld.Job or PvpWarriorPolicy.Job && action == Pld.Rampart) return false;
        if (RoleSelf(action, player.CurrentHp, player.MaxHp))
            return TrySupplement(manager, player, action, now);
        if (action is not (43248 or 43251 or 43254 or 43257 or 43291) ||
            !IsHostile(row, player.ClassJob.RowId, true) ||
            Choose(player, row, visible, true, role: true) is not { } enemy) return false;
        return TrySupplement(manager, player, action, now, enemy.GameObjectId);
    }

    // Check the actual role slot. CC and the Wolves' Den do not offer this action.
    private bool TrySpeedStar(ActionManager* manager, IPlayerCharacter player, bool attacking, long now)
    {
        if (!Preferences.Current.PvpAutoRole || player.ClassJob.RowId is not (23 or 31 or 38) ||
            client.TerritoryType == PvpTargetPolicy.Den || now < nextSupplement.GetValueOrDefault(SpeedStar) ||
            data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(client.TerritoryType)
                is not { IsPvpZone: true, TerritoryIntendedUse.RowId: 18 or 39 } zone ||
            !SpeedStarReady(zone.TerritoryIntendedUse.RowId, manager->GetAdjustedActionId(RoleSlot),
                player.StatusList.Any(x => x.StatusId == SpeedStarBuff), attacking, GcdRemaining(manager))) return false;
        // Casting another ability while running can cancel the stronger Sprint.
        if (!attacking && player.StatusList.Any(x => x.StatusId is 1342 or 2996 or 2997 or 3125 or 4385)) return false;
        return TrySupplement(manager, player, SpeedStar, now);
    }

    private bool TrySprint(ActionManager* manager, IPlayerCharacter player, long now)
    {
        if (AutoMount && diagnostics.Mount.ProtectOpening(now)) return false;
        if (!Preferences.Current.PvpAutoSprint || client.TerritoryType == PvpTargetPolicy.Den ||
            now < nextSupplement.GetValueOrDefault(Sprint) || now - lastCast < 1200) return false;
        var map = AgentMap.Instance();
        Span<uint> storage = stackalloc uint[64];
        if (map == null || !CanSprint(map->IsPlayerMoving, storage[..CopyStatuses(player, storage)]) ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(PvpTargetPolicy.BasicAttack(player.ClassJob.RowId)) is not { } basic ||
            Choose(player, basic, visibleTarget(), false, probe: true) != null)
        {
            sprintWindow.Reset();
            return false;
        }
        if (!sprintWindow.Ready(now, probeObstructed)) return false;
        return TrySupplement(manager, player, Sprint, now);
    }

    private bool TrySupplement(ActionManager* manager, IPlayerCharacter player, uint action, long now, ulong enemy = 0,
        bool earlyGuard = false, ulong contact = 0)
    {
        if (now < nextSupplement.GetValueOrDefault(action) ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(action) is not { IsPvP: true } row ||
            row.TargetArea || row.AffectsPosition || row.ActionCategory.RowId != 4 ||
            (enemy == 0 && !row.CanTargetSelf) ||
            (row.IsRoleAction ? manager->GetAdjustedActionId(RoleSlot) != action :
                action is not (Purify or Guard or Recuperate or Sprint or Elixir) && row.ClassJob.RowId != player.ClassJob.RowId))
            return false;
        var aid = enemy == 0 && contact == 0 && row.CanTargetParty && Preferences.Current.PvpPreferSelected
            ? PreferredSupplement(manager, player, row) : 0;
        var target = enemy != 0 ? enemy : aid != 0 ? aid : player.GameObjectId;
        if (manager->GetAdjustedActionId(action) != action ||
            manager->GetActionStatus(ActionType.Action, action, target) != 0) return false;
        if (!RotationEnabled || manager->ActionQueued || now < holdUntil || hasSoftTarget()) return true;
        var earthHeal = action == 29483 && enemy == 0 && contact == 0 && Low(player.CurrentHp, player.MaxHp, 65);
        if (!earthHeal && !GuardAllowsAction(action, enemy != 0 ? enemy : contact)) return false;
        var empty = visibleTarget() == 0;
        submitting = true;
        try
        {
            nextTick = now + 200;
            var before = manager->LastUsedActionSequence;
            var sent = aid != 0 ? SendSelectedAid(manager, action, aid) :
                manager->UseAction(ActionType.Action, action, target);
            if (sent == null) return true;
            if (!RecordAttempt(manager, action, now, before, sent.Value, enemy != 0 ? enemy : contact))
            {
                nextSupplement[action] = now + 500;
                Blocked(action, 0, "补充技能提交被拒绝");
                DescribeBlock(now);
                return true;
            }
            if (action != Guard)
                nextSupplement[action] = now + (action == Recuperate ? 1050 : 1500);
            else if (earlyGuard)
            {
                // Keep the recent loss sample until Guard actually takes
                // effect. A rejection should not erase the burst warning.
                ++earlyGuards;
                log.Information("[PvP] 已提交提前防御，近 1 秒损失 {Drop}% 最大体力，当前剩余 {Hp}%，锁定 {Aiming} 人，近 1.2 秒命中 {Incoming} 人。",
                    burst.DropPercent, player.CurrentHp * 100UL / Math.Max(1u, player.MaxHp), Awareness.Targeting, Awareness.Attackers);
            }
            lastCast = now;
            ++submitted;
            ++supplements;
            if (empty && enemy != 0) ObserveEmptyCast(action, true);
            state = $"自动循环中，已提交「{row.Name}」。";
            if (loggedSupplements.Add(action))
                log.Information("[PvP] 首次补充技能 {Action}，返回时主目标为空 {Empty}。", action, visibleTarget() == 0);
            return true;
        }
        finally { submitting = false; }
    }
}
