using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Mch = LocalToolkit.PvpMachinistPolicy;
using static LocalToolkit.PvpScatterPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private bool TryScatter(ActionManager* manager, IPlayerCharacter player, ulong visible, long now,
        bool wildfire, out Plan plan)
    {
        plan = default;
        const uint id = Mch.Scatter;
        if (manager == null || !AllSkills && resolver == null || !RotationEnabled || now < holdUntil ||
            manager->ActionQueued || manager->AnimationLock > 0 || manager->AreaTargetingActionId != 0 ||
            (id == rejectedAction && now < retryRejected) || hasSoftTarget() || visibleTarget() != visible ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not
                { CastType: 3, Range: 12, EffectRange: 12, CooldownGroup: 1, ActionCategory.RowId: 3 } row ||
            !IsHostile(row, Mch.Job, true) || ActionManager.MemberFunctionPointers.GetRecastGroupDetail == null)
            return false;
        var recast = manager->GetRecastGroupDetail(row.CooldownGroup - 1);
        if (recast == null || (recast->IsActive && recast->Total > recast->Elapsed) ||
            manager->GetAdjustedActionId(id) != id) return false;

        // Count nearby opponents even if they cannot be the primary target
        // (Guard, obstructed view, etc.). Never assume a second hit on overflow.
        var territory = client.TerritoryType;
        var origin = player.Position;
        var actor = (GameObject*)player.Address;
        var prefer = Preferences.Current.PvpPreferSelected ? visible : 0;
        var rifleReach = RotationRange(25);
        var reach = RotationRange(row.Range);
        ulong preferred = 0;
        Span<Enemy> nearby = stackalloc Enemy[72];
        var count = 0;
        Span<uint> own = stackalloc uint[64], other = stackalloc uint[64];
        var self = own[..CopyStatuses(player, own)];
        var reserve = Preferences.Current.PvpBurstAfterGuard && InPvpFight && PvpGuardImpact.Reserve(id);
        var impact = reserve ? GuardImpact(id) : 0;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IBattleChara { IsTargetable: true, IsDead: false, Address: not 0, CurrentHp: > 0 } enemy ||
                enemy.GameObjectId is 0 or 0xE0000000 || enemy.GameObjectId == player.GameObjectId ||
                !EligibleEnemy(territory, enemy))
                continue;
            var delta = enemy.Position - origin;
            var offset = new Vector2(delta.X, delta.Z);
            var edge = Math.Max(0, offset.Length() - player.HitboxRadius - enemy.HitboxRadius);
            var target = (GameObject*)enemy.Address;
            // A valid hand-picked enemy can be in rifle range but outside
            // Scattergun range. Retain the original plan in that case.
            if (enemy.GameObjectId == prefer && edge <= rifleReach &&
                (!Preferences.Current.PvpAvoidGuarded || !HasActiveGuard(enemy)) &&
                ActionManager.CanUseActionOnTarget(Mch.Basic, target) &&
                ActionManager.GetActionInRangeOrLoS(Mch.Basic, actor, target) is 0 or 565)
                preferred = prefer;
            if (!InScanRange(edge, reach) || !ActionManager.CanUseActionOnTarget(id, target))
                continue;
            if (count == nearby.Length) return false;
            var statuses = other[..CopyEnemyStatuses(enemy, other)];
            var hp = PvpTargetPolicy.EffectiveHp(enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage,
                PvpMitigation.DamageTaken(id, statuses, self));
            var guarding = PvpGuardPolicy.Guarded(statuses);
            var skip = guarding && (!Preferences.Current.PvpAvoidGuarded ||
                PvpGuardPolicy.Skip(true, id, enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage, statuses, self, territory));
            nearby[count++] = new(enemy.GameObjectId, offset, enemy.HitboxRadius, edge, hp,
                focus.Count(now, enemy.EntityId), skip || reserve &&
                    !guardWatch.CanSpend(enemy.EntityId, Environment.TickCount64, impact, id, statuses, self),
                guarding || ImmuneToPush(statuses));
        }
        if (count == 0) return false;
        nearby = nearby[..count];
        Vector2? crystal = TryCrystalPosition(out var point)
            ? new Vector2(point.X - origin.X, point.Z - origin.Z) : null;
        Enemy best = default;
        var reason = Reason.None;
        var turn = false;
        foreach (var candidate in nearby)
        {
            var proposed = Evaluate(candidate, nearby, crystal, wildfire, reach);
            if (!Better(candidate, proposed, best, reason, preferred) ||
                objects.SearchById(candidate.Id) is not IBattleChara { Address: not 0 } enemy) continue;
            var code = ActionManager.GetActionInRangeOrLoS(id, actor, (GameObject*)enemy.Address);
            var status = manager->GetActionStatus(ActionType.Action, id, candidate.Id);
            if (!CanAim(code, status, waitingForTurn || now < nextFace, out var face)) continue;
            if (face)
            {
                var forward = new Vector2(MathF.Sin(player.Rotation), MathF.Cos(player.Rotation));
                var dot = Vector2.Dot(forward, Vector2.Normalize(candidate.Offset));
                if (!PvpAbilityPolicy.MayFace(565, row.NeedToFaceTarget, candidate.Edge, row.Range, dot) ||
                    !InPvpSight(enemy)) continue;
            }
            (best, reason, turn) = (candidate, proposed, face);
        }
        if (reason == Reason.None || objects.SearchById(best.Id) is not IBattleChara
                { IsTargetable: true, IsDead: false, Address: not 0, CurrentHp: > 0 } chosen ||
            !AllSkills && !Mch.PlayerSkill(resolver!.Recommend(chosen)) ||
            (turn && !TryFace(manager, chosen, row, true)) ||
            !ActionManager.CanUseActionOnTarget(id, (GameObject*)chosen.Address) ||
            ActionManager.GetActionInRangeOrLoS(id, actor, (GameObject*)chosen.Address) != 0 ||
            manager->GetActionStatus(ActionType.Action, id, best.Id) != 0) return false;
        plan = new(id, best.Id, best.Id);
        return true;
    }
}
