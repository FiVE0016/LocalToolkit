using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Full = LocalToolkit.PvpFullRotation;
using War = LocalToolkit.PvpWarriorPolicy;
using Mch = LocalToolkit.PvpMachinistPolicy;
using Smn = LocalToolkit.PvpSummonerPolicy;
using Ast = LocalToolkit.PvpAstrologianPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private bool AllSkills => RotationEnabled && Full.Enabled(RotationEnabled, Preferences.Current.PvpAllSkills,
        client.IsPvPExcludingDen, client.TerritoryType, completed, InDuel);
    private uint fullJob;
    private long nextMove, nextSupport, fullReadyAt, lastBasicInput, lastReserve;
    private Vector3 returnPoint;
    private long returnUntil;
    private uint returnAction;
    private readonly Dictionary<uint, long> retryFull = new();

    private void ResetFullRotation()
    {
        retryFull.Clear();
        fullJob = returnAction = 0;
        nextMove = nextSupport = fullReadyAt = lastBasicInput = lastReserve = returnUntil = 0;
    }

    private bool InPvpSight(IBattleChara target)
    {
        if (!AllSkills) return resolver?.InSight(target) == true;
        if (objects.LocalPlayer is not { Address: not 0 } player || target.Address == 0) return false;
        var basic = PvpTargetPolicy.BasicAttack(player.ClassJob.RowId);
        if (basic == 0) return false;
        var native = ActionManager.GetActionInRangeOrLoS(basic, (GameObject*)player.Address, (GameObject*)target.Address);
        if (native is 0 or 562) return native == 0;
        // A ranged skill may be available outside a melee opener's reach.
        // Ground placement still requires an actual floor and clear ray.
        return BGCollisionModule.MemberFunctionPointers.RaycastMaterialFilter == null ||
            GroundLineClear(player.Position, target.Position);
    }

    private static float Edge(IBattleChara a, IBattleChara b) =>
        Math.Max(0, Vector3.Distance(a.Position, b.Position) - a.HitboxRadius - b.HitboxRadius);

    // An enemy visible only in the expanded search band must not suppress a
    // valid execution or travel action unless the opener can actually reach it.
    private bool InBasicReach(IPlayerCharacter player, IPlayerCharacter enemy, Skill basic, float edge) =>
        edge <= RotationRange(basic.Range) && (edge <= basic.Range ||
            ActionManager.GetActionInRangeOrLoS(basic.RowId, (GameObject*)player.Address, (GameObject*)enemy.Address) == 0);

    private static int Health(IBattleChara a) => a.CurrentHp == 0 || a.MaxHp == 0 ? 0 :
        (int)Math.Clamp(a.CurrentHp * 100UL / a.MaxHp, 1UL, 100UL);

    private readonly record struct Field(IPlayerCharacter Player, ulong Visible, long Now, bool Combat,
        uint Job, uint ZoneUse, uint Role, float Gcd, int Hp, IPlayerCharacter? Nearest, float Distance,
        int Enemies, int Hurt, bool FullGauge, uint LowHp, IPlayerCharacter? OpenTarget, Ast.Group Group,
        IPlayerCharacter? SelectedEnemy, IPlayerCharacter? SelectedAlly);

    private Field ScanField(ActionManager* manager, IPlayerCharacter player, ulong visible, long now, bool combat)
    {
        var job = player.ClassJob.RowId;
        var basic = PvpTargetPolicy.BasicAttack(job);
        var use = data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>()
            .GetRowOrDefault(client.TerritoryType)?.TerritoryIntendedUse.RowId ?? 0;
        var role = !InDuel && use is 18 or 39 && Preferences.Current.PvpAutoRole
            ? manager->GetAdjustedActionId(PvpAbilityPolicy.RoleSlot) : 0;
        var count = 0;
        var enemies20 = 0;
        var lowHp = uint.MaxValue;
        float closest = float.PositiveInfinity;
        // A guarding opponent still counts for danger, support, Guard breaks and movement.
        // Keep a second contact for offensive circles and ground placement.
        var avoidGuarded = Preferences.Current.PvpAvoidGuarded;
        var openDistance = float.PositiveInfinity;
        IPlayerCharacter? nearest = null, openTarget = null, selectedEnemy = null;
        var prefer = Preferences.Current.PvpPreferSelected;
        // Keep the full defensive picture even with a negative preference.
        var scanRange = Math.Max(50, RotationRange(50));
        var executeRange = ProbeRange(40);
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsDead: false, IsTargetable: true, CurrentHp: > 0, Address: not 0 } enemy ||
                enemy.GameObjectId is 0 or 0xE0000000 || enemy.GameObjectId == player.GameObjectId ||
                !IsDuelOpponent(enemy.EntityId)) continue;
            var edge = Edge(player, enemy);
            if (!(edge <= scanRange) || !ActionManager.CanUseActionOnTarget(basic, (GameObject*)enemy.Address)) continue;
            if (edge <= 15) ++count;
            if (job == Ast.Job && Vector3.Distance(player.Position, enemy.Position) <= 20 + enemy.HitboxRadius)
                ++enemies20;
            if (edge <= executeRange) lowHp = Math.Min(lowHp, enemy.CurrentHp);
            var selected = PvpTargetPolicy.Preferred(prefer, visible, enemy.GameObjectId);
            if (!selected && edge >= openDistance) continue;
            var guarded = avoidGuarded && HasActiveGuard(enemy);
            if ((!selected && guarded && edge >= closest) || !InPvpSight(enemy)) continue;
            if (selected) selectedEnemy = enemy;
            if (edge < closest) (nearest, closest) = (enemy, edge);
            if (!guarded && edge < openDistance) (openTarget, openDistance) = (enemy, edge);
        }
        var gauge = LimitBreakController.Addresses.Instance.Value == 0 ? null : LimitBreakController.Instance();
        var group = job == Ast.Job ? AstGroup(player, enemies20) : default;
        return new(player, visible, now, combat, job, use, role, GcdRemaining(manager), Health(player),
            nearest, closest, count, job == Ast.Job ? group.Hurt15 : HurtParty(player, 25),
            gauge != null && gauge->BarUnits > 0 && gauge->CurrentUnits == gauge->BarUnits, lowHp, openTarget, group,
            selectedEnemy, selectedEnemy == null ? SelectedAlly(player, visible) : null);
    }

    // Independent of the virtual button and of which Wrath presets are enabled.
    // Try actual actions on this job only. One use consumes the entire tick.
    private void FullRotation(ActionManager* manager, IPlayerCharacter player, ulong visible, long now, bool combat)
    {
        var job = player.ClassJob.RowId;
        if (Full.Buttons(job).IsEmpty || PvpTargetPolicy.BasicAttack(job) == 0)
        {
            state = "等待切换到有对战技能的职业。";
            return;
        }
        if (fullJob != job)
        {
            ResetFullRotation();
            fullJob = job;
        }
        var f = ScanField(manager, player, visible, now, combat);
        if (f.Distance <= 25) fullReadyAt = now;
        Span<uint> storage = stackalloc uint[64];
        var self = storage[..CopyStatuses(player, storage)];
        if (PvpAbilityPolicy.Incapacitated(self)) { state = "受控中，等待恢复行动。"; return; }
        var cfg = Preferences.Current;
        if (combat && job == Smn.Job && TrySummonerGround(manager, player, visible, now)) return;
        if (combat && f.FullGauge && job == War.Job &&
            TryWarriorLimit(manager, player, visible, now, out var scream) && SendFull(manager, f, scream)) return;
        if (job == Mch.Job && cfg.PvpMachinistAllAttacks && f.FullGauge &&
            TryMachinistLimit(manager, player, visible, now, out var spite) && SendFull(manager, f, spite)) return;
        if (waitingForTurn) return;
        var support = PvpHealerSupport.Actions(job);
        var aid = job == Ast.Job ? SelectSupport(manager, f, self, support) : default;
        if (aid.Action != 0 && Ast.BeforeLimit(aid.Priority) && SendSupport(manager, f, aid)) return;
        if ((combat || job == Ast.Job && self.Contains(4332u) || cfg.PvpSmartLimit && f.FullGauge && HasBurstTarget(f, true)) &&
            TryLimits(manager, f, self)) return;
        if (job == Ast.Job)
        {
            if (aid.Action != 0 && !Ast.BeforeLimit(aid.Priority) && SendSupport(manager, f, aid)) return;
        }
        else
        {
            // Keep each other job's original order. A failed final check on one
            // button must still let the next support action compete this tick.
            for (var i = 0; i < support.Length; ++i)
            {
                aid = SelectSupport(manager, f, self, support.Slice(i, 1));
                if (aid.Action != 0 && SendSupport(manager, f, aid)) return;
            }
        }
        if (f.Nearest != null)
        {
            Span<uint> buttons = stackalloc uint[17];
            var actions = buttons[..JobActions(manager, f, self, buttons)];
            if (cfg.PvpExecute && TryExecute(manager, f, self, buttons, actions.Length)) return;
            if (waitingForTurn) return;
            if (job == Mch.Job && cfg.PvpMachinistAllAttacks && combat &&
                (TryDetonate(manager, player, now) || TryUnplannedTurret(manager, player, visible, now))) return;
            if (TryRole(manager, f, self)) return;
            if (TryJobButtons(manager, f, self, actions)) return;
            if (waitingForTurn)
            {
                diagnostics.Wait(RotationCheck.Turn);
                state = "正在转向并复查范围。";
                return;
            }
        }
        var basic = data.GetExcelSheet<Skill>().GetRow(PvpTargetPolicy.BasicAttack(job));
        var attackRange = RotationRange(basic.Range);
        var close = f.Nearest != null && InBasicReach(player, f.Nearest, basic, f.Distance);
        if (close && f.OpenTarget == null && cfg.PvpAvoidGuarded)
        {
            diagnostics.Wait(RotationCheck.Immune);
            state = "敌人正在防御，等待破防、可斩杀技能或其他目标。";
            return;
        }
        if (!close && TrySealRockMount(manager, player, now)) return;
        if (!close && (combat && TrySpeedStar(manager, player, false, now) || TrySprint(manager, player, now))) return;
        diagnostics.Wait(close ? f.Gcd > 0 ? RotationCheck.Gcd : RotationCheck.Skill :
            f.Nearest == null ? f.Enemies > 0 ? RotationCheck.Obstructed : RotationCheck.NoEnemy : RotationCheck.Distant);
        state = close ? f.Gcd > 0 ? "全职业循环中，等待公共冷却或可用能力技。" : "全职业循环中，复查技能和目标状态。" :
            f.Nearest == null ? "等待射程及视线内的敌人。" :
            f.Distance <= attackRange ? $"最近敌人约 {f.Distance:F1} 米，已进入搜索范围，基础攻击尚不可用。" :
            $"最近敌人约 {f.Distance:F1} 米，等待可用远程技能或位移。";
    }

    private bool SendFull(ActionManager* manager, Field f, Plan plan)
    {
        if (f.Now < retryFull.GetValueOrDefault(plan.Action) ||
            plan.Action == rejectedAction && f.Now < retryRejected ||
            !ReadyToSubmit(manager, plan) || !CanSendFull(manager, f)) return false;
        retryFull[plan.Action] = f.Now + 450;
        if (plan.Enemy != 0)
        {
            fullReadyAt = f.Now;
            diagnostics.Recommend(f.Now, plan.Action, plan.Enemy);
        }
        blockedAction = blockedCode = 0;
        SubmitPlan(manager, plan, f.Visible, f.Now);
        return true;
    }

    private bool CanSendFull(ActionManager* manager, Field f) => AllSkills && InPvp() &&
        !f.Player.IsDead && f.Player.CurrentHp > 0 && !f.Player.IsCasting && f.Player.ClassJob.RowId == f.Job &&
        !hasSoftTarget() && visibleTarget() == f.Visible && f.Now >= holdUntil &&
        manager->AnimationLock <= 0 && !manager->ActionQueued && manager->AreaTargetingActionId == 0;

    private bool CanTry(ActionManager* manager, Field f, Skill row)
    {
        if (!row.IsPvP || row.RowId is 0 or >= PvpTargetPolicy.SingleTarget ||
            row.ActionCategory.RowId is not (2 or 3 or 4 or 15) ||
            (row.IsRoleAction ? row.RowId != f.Role || !MatchesRole(row.ClassJobCategory.Value, f.Job) :
                row.ClassJob.RowId != f.Job) ||
            f.Now < retryFull.GetValueOrDefault(row.RowId) ||
            (row.RowId == rejectedAction && f.Now < retryRejected) ||
            (row.AffectsPosition || Full.Retreat(row.RowId)) && f.Now < nextMove ||
            (row.CooldownGroup == 58 || row.AdditionalCooldownGroup == 58) && f.Gcd > 0 ||
            PvpAllLimits.IsLimit(row.RowId) && !f.FullGauge) return false;
        if (row.Cast100ms <= 0 || row.RowId is Mch.Basic or 29391 || SummonerStationary()) return true;
        return ActionManager.MemberFunctionPointers.GetAdjustedCastTime != null &&
            ActionManager.GetAdjustedCastTime(ActionType.Action, row.RowId, applyProcs: true) == 0;
    }

    private bool TryRole(ActionManager* manager, Field f, ReadOnlySpan<uint> self)
    {
        if (f.Role == 0 || f.Role == PvpAbilityPolicy.RoleSlot || f.Role is 43250 or 43255 or 43256) return false;
        if (f.Role == PvpAbilityPolicy.SpeedStar)
            return f.Combat && (f.Distance <= 25 || !AutoMount) && TrySpeedStar(manager, f.Player, true, f.Now);
        if (f.Role == Smn.Comet && (f.Job == Smn.Job || f.Distance <= 12 || !f.Combat ||
            summonerStand.ElapsedMs < 1000 || f.Hp < 65 || burst.Threatened)) return false;
        // Directed role actions use their own range in TryOffensiveButton.
        // Preserve the existing proximity trigger for untargeted role buffs.
        if (f.Distance > 25 && f.Role is 43243 or 43244 or 43246 or 43247) return false;
        return TryOffensiveButton(manager, f, self, f.Role);
    }

    private int JobActions(ActionManager* manager, Field f, ReadOnlySpan<uint> self, Span<uint> actions)
    {
        var cfg = Preferences.Current;

        var chain = Full.Step(f.Job, manager->Combo.Action, manager->Combo.Timer);
        if (f.Job == War.Job) chain = WarriorAttack(manager, f.Player);
        if (f.Job == PvpPaladinPolicy.Job)
            chain = PvpPaladinPolicy.Step(manager->Combo.Action, manager->Combo.Timer, self);
        var buttons = Full.Buttons(f.Job);

        var n = 0;
        foreach (var button in buttons)
        {
            var id = f.Job == Ast.Job && button is Ast.Draw or Ast.DoubleCast or Ast.Macrocosmos or 41506
                ? AstButton(manager, button) : AdjustJobAction(manager, f.Job, button);
            if (f.Job == Ast.Job && Ast.Card(id) && (button != Ast.Draw || !Ast.CardReady(id, id, self))) continue;
            if (id >= PvpTargetPolicy.SingleTarget)
            {
                ++diagnostics.VirtualReturns;
                continue;
            }
            if (id == 0 || Full.Placeholder(id) ||
                id == Mch.Turret || id == Mch.Detonate || PvpAllLimits.IsLimit(id)) continue;
            if (f.Job == Mch.Job && !cfg.PvpMachinistAllAttacks && button != Mch.Basic) continue;
            if (PvpHealerSupport.Actions(f.Job).Contains(id) &&
                id is not (29484 or 29660 or 29261 or 39184 or 29234)) continue;
            actions[n++] = id;
        }
        if (chain != 0)
        {
            var step = AdjustJobAction(manager, f.Job, chain);
            if (step is > 0 and < PvpTargetPolicy.SingleTarget) actions[n++] = step;
            else if (step >= PvpTargetPolicy.SingleTarget) ++diagnostics.VirtualReturns;
        }
        return n;
    }

    private bool TryJobButtons(ActionManager* manager, Field f, ReadOnlySpan<uint> self, Span<uint> actions)
    {
        var cfg = Preferences.Current;
        var basic = PvpTargetPolicy.BasicAttack(f.Job);
        var sheet = data.GetExcelSheet<Skill>();
        if (cfg.PvpSmartBurst && HasBurstTarget(f, false))
            PvpTacticalPolicy.OrderBurst(actions, self, client.TerritoryType);
        // Spend transformed actions before their short-lived status disappears.
        // Alternate a GCD pass and a weave pass. A rejected candidate never
        // prevents a different ready button or an in-range basic attack.
        for (var phase = 0; phase < 4; ++phase)
        {
            foreach (var id in actions)
            {
                if (sheet.GetRowOrDefault(id) is not { } row || !CanTry(manager, f, row)) continue;
                var weaponskill = row.CooldownGroup == 58 || row.AdditionalCooldownGroup == 58;
                var regular = id == basic || Full.Chain(f.Job).Contains(id) || id == 29653;
                var urgent = !regular && !row.IsPlayerAction;
                var stage = urgent ? 0 : regular ? 3 : weaponskill ? 1 : 2;
                if (stage != phase || !weaponskill && !cfg.PvpAutoAbilities ||
                    f.Gcd > 0 && !PvpAbilityPolicy.Weave(f.Gcd) && !urgent && !row.AffectsPosition) continue;
                // TryExecute has already had the first chance to spend a lethal copy.
                if (f.Job == Ast.Job && KeepAstCharge(manager, id, f.Group.NeedsHealing)) continue;
                if (id == Mch.Scatter)
                {
                    if (TryScatter(manager, f.Player, f.Visible, f.Now, self.Contains(2018u), out var plan) &&
                        SendFull(manager, f, plan)) return true;
                }
                else if (TryOffensiveButton(manager, f, self, id)) return true;
                if (waitingForTurn) return true;
            }
        }
        return false;
    }
}
