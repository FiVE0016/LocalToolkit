using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Skill = Lumina.Excel.Sheets.Action;
using Mch = LocalToolkit.PvpMachinistPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private long nextTurret, nextSpite;
    private int turrets, scatterShots, limitBreaks;

    // The single-target opener has a 25y range. Check the actual 50y LB
    // independently, but still require a live Wrath preset for this enemy.
    private bool TryMachinistLimit(ActionManager* manager, IPlayerCharacter player, ulong visible,
        long now, out Plan plan)
    {
        plan = default;
        if (now < nextSpite || LimitBreakController.Addresses.Instance.Value == 0) return false;
        var gauge = LimitBreakController.Instance();
        if (gauge == null || gauge->BarUnits == 0 || gauge->CurrentUnits < gauge->BarUnits ||
            manager->GetAdjustedActionId(Mch.Spite) != Mch.Spite) return false;
        var sheet = data.GetExcelSheet<Skill>();
        if (sheet.GetRowOrDefault(Mch.Spite) is not { } row || row.ActionCategory.RowId != 15 ||
            !IsHostile(row, Mch.Job, false) || row.AffectsPosition) return false;
        var enemy = Choose(player, row, visible, false, probe: true, finisher: true);
        if (enemy == null || !AllSkills && !Mch.PlayerSkill(resolver!.Recommend(enemy))) return false;
        var readyEnemy = Choose(player, row, visible, true, finisher: true);
        if (readyEnemy == null || readyEnemy.GameObjectId != enemy.GameObjectId ||
            manager->GetActionStatus(ActionType.Action, Mch.Spite, enemy.GameObjectId) != 0) return false;
        plan = new(Mch.Spite, enemy.GameObjectId, enemy.GameObjectId);
        return true;
    }

    private double MachinistHp(IPlayerCharacter player, IBattleChara enemy, uint action)
    {
        Span<uint> self = stackalloc uint[64], other = stackalloc uint[64];
        var effects = other[..CopyEnemyStatuses(enemy, other)];
        var own = self[..CopyStatuses(player, self)];
        if (Preferences.Current.PvpBurstAfterGuard && InPvpFight && PvpGuardImpact.Reserve(action) &&
            !guardWatch.CanSpend(enemy.EntityId, Environment.TickCount64, GuardImpact(action), action, effects, own))
            return double.PositiveInfinity;
        if (PvpGuardPolicy.Skip(Preferences.Current.PvpAvoidGuarded, action, enemy.CurrentHp, enemy.MaxHp,
                enemy.ShieldPercentage, effects, own, client.TerritoryType))
            return double.PositiveInfinity;
        var taken = PvpMitigation.DamageTaken(action, effects, own);
        return PvpTargetPolicy.EffectiveHp(enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage, taken);
    }

    // Weave around the existing Wrath recommendation. A rejected ground action
    // cannot enter the manual ground cursor or continually block normal attacks.
    private bool TryMachinistWeave(ActionManager* manager, IPlayerCharacter player, Plan plan, ulong visible, long now)
    {
        if (!PvpAbilityPolicy.Weave(GcdRemaining(manager)) || plan.Action is Mch.Analysis or Mch.Wildfire ||
            objects.SearchById(plan.Enemy) is not IBattleChara { IsDead: false, IsTargetable: true } enemy)
            return false;
        if (player.StatusList.Any(x => x.StatusId == 3149) &&
            manager->GetAdjustedActionId(Mch.Wildfire) == Mch.Wildfire &&
            data.GetExcelSheet<Skill>().GetRowOrDefault(Mch.Wildfire) is { } wildfire &&
            IsHostile(wildfire, Mch.Job, true) &&
            Choose(player, wildfire, visible, true) is { } victim &&
            TrySupplement(manager, player, Mch.Wildfire, now, victim.GameObjectId)) return true;

        return TurretReady(manager, player, now) && TryPlaceTurret(manager, player, enemy, visible, now);
    }

    private bool TurretReady(ActionManager* manager, IPlayerCharacter player, long now)
    {
        if (now < nextTurret || now < nextTurretSearch || ActionManager.MemberFunctionPointers.UseActionLocation == null ||
            ActionManager.MemberFunctionPointers.GetExtraParamForSummonAction == null ||
            player.StatusList.Any(x => x.StatusId == 3155) ||
            manager->GetAdjustedActionId(Mch.Turret) != Mch.Turret ||
            manager->GetActionStatus(ActionType.Action, Mch.Turret) != 0 ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(Mch.Turret) is not { IsPvP: true, TargetArea: true,
                AffectsPosition: false, Range: 25, ClassJob.RowId: Mch.Job, ActionCategory.RowId: 4 }) return false;
        return true;
    }

    // The independent ground check only runs after a failed opening range
    // probe, never after an unresolved, paused or occupied Wrath button.
    private bool TryUnplannedTurret(ActionManager* manager, IPlayerCharacter player, ulong visible, long now)
    {
        if (!InPvpFight ||
            !Mch.TurretWindow(GcdRemaining(manager)) || !TurretReady(manager, player, now)) return false;
        nextTurretSearch = now + 300;
        var enemy = TurretCandidate(player, visible, now);
        if (enemy == null || !AllSkills && !Mch.PlayerSkill(resolver!.Recommend(enemy))) return false;
        nextTurretSearch = now;
        return TryPlaceTurret(manager, player, enemy, visible, now);
    }

    private bool TryPlaceTurret(ActionManager* manager, IPlayerCharacter player, IBattleChara enemy, ulong visible, long now)
    {
        var selected = PvpTargetPolicy.Preferred(Preferences.Current.PvpPreferSelected, visible, enemy.GameObjectId);
        if (!TryTurretPoint(player, enemy, now, selected, out var point) || !GuardAllowsAction(Mch.Turret, enemy.GameObjectId))
            return false;
        if (!RotationEnabled || manager->ActionQueued || manager->AreaTargetingActionId != 0 ||
            visibleTarget() != visible || hasSoftTarget() || now < holdUntil) return true;
        submitting = true;
        try
        {
            nextTick = now + 200;
            nextTurret = now + 3000;
            var extra = ActionManager.GetExtraParamForSummonAction(Mch.Turret);
            var before = manager->LastUsedActionSequence;
            if (!RecordAttempt(manager, Mch.Turret, now, before,
                manager->UseActionLocation(ActionType.Action, Mch.Turret, 0xE0000000UL, &point, extra, 0), enemy.GameObjectId))
            {
                state = "炮塔落点未被接受，继续普通循环。";
                return true;
            }
            lastCast = now;
            ++submitted;
            ++supplements;
            if (++turrets == 1) log.Information("[PvP] 首次自动提交象式浮空炮塔。");
            state = "自动循环中，已提交象式浮空炮塔。";
            return true;
        }
        finally { submitting = false; }
    }

    private bool TryMachinistWeapon(ActionManager* manager, IPlayerCharacter player, ulong visible,
        long now, Plan original, out Plan plan)
    {
        plan = default;
        if (GcdRemaining(manager) > 0 || original.Action is Mch.Analysis or Mch.Wildfire or Mch.FullMetal) return false;
        Span<uint> statuses = stackalloc uint[64];
        var self = statuses[..CopyStatuses(player, statuses)];
        var tool = Mch.Tool(self);
        var heat = self.Contains(3149u);
        if (TryScatter(manager, player, visible, now, self.Contains(2018u), out plan)) return true;
        if (waitingForTurn) return false;
        // A backup opener/tool must not displace a ready Wrath burst.
        var basic = original.Action is 0 or Mch.Basic or Mch.Blazing;
        if (!basic || heat) return false;
        Span<uint> ordered = stackalloc uint[] { Mch.FullMetal, tool };
        var sheet = data.GetExcelSheet<Skill>();
        foreach (var id in ordered)
        {
            if (id == 0 || id == original.Action || (id == rejectedAction && now < retryRejected) ||
                manager->GetAdjustedActionId(id) != id ||
                sheet.GetRowOrDefault(id) is not { } row || !IsHostile(row, Mch.Job, true)) continue;
            // Probe first: do not turn for an unavailable cooldown.
            var enemy = Choose(player, row, visible, false, probe: true);
            if (enemy == null || manager->GetActionStatus(ActionType.Action, id, enemy.GameObjectId) is not (0 or 565))
                continue;
            var chosen = Choose(player, row, visible, true);
            if (chosen == null || chosen.GameObjectId != enemy.GameObjectId ||
                manager->GetActionStatus(ActionType.Action, id, chosen.GameObjectId) != 0) continue;
            plan = new(id, chosen.GameObjectId, chosen.GameObjectId);
            return true;
        }
        return false;
    }

    private bool TryDetonate(ActionManager* manager, IPlayerCharacter player, long now)
    {
        if (manager->GetAdjustedActionId(Mch.Wildfire) != Mch.Detonate) return false;
        foreach (var status in player.StatusList)
            if (status.StatusId == 2018 && Mch.ShouldDetonate(status.RemainingTime))
            {
                var avoidGuarded = Preferences.Current.PvpAvoidGuarded || Preferences.Current.PvpBurstAfterGuard;
                var victim = avoidGuarded ? MarkedVictim(player.EntityId, 1323) : 0;
                if (avoidGuarded && victim == 0) return false;
                return TrySupplement(manager, player, Mch.Detonate, now, contact: victim);
            }
        return false;
    }
}
