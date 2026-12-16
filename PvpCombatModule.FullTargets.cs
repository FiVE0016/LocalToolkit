using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Full = LocalToolkit.PvpFullRotation;
using War = LocalToolkit.PvpWarriorPolicy;
using Smn = LocalToolkit.PvpSummonerPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private IPlayerCharacter? PartyMember(IPlayerCharacter player, int i)
    {
        if (i < 0) return player;
        if (party[i] is not { EntityId: > 0 and not 0xE0000000 } info || info.EntityId == player.EntityId) return null;
        return objects.SearchById(info.EntityId) is IPlayerCharacter
            { IsDead: false, IsTargetable: true, CurrentHp: > 0, Address: not 0 } ally ? ally : null;
    }

    private int HurtParty(IPlayerCharacter player, int radius)
    {
        var count = 0;
        for (var i = -1; i < Math.Min(8, party.Length); ++i)
            if (PartyMember(player, i) is { } ally && Health(ally) is > 0 and <= 70 &&
                Vector3.DistanceSquared(player.Position, ally.Position) <= radius * radius) ++count;
        return count;
    }

    private bool TrySupport(ActionManager* manager, Field f, ReadOnlySpan<uint> self)
    {
        if (f.Now < nextSupport || !f.Combat && f.Distance > 30 && f.Hurt == 0 && f.Job is not (38 or 40))
            return false;
        var sheet = data.GetExcelSheet<Skill>();
        Span<uint> storage = stackalloc uint[64];
        foreach (var id in PvpHealerSupport.Actions(f.Job))
        {
            if (sheet.GetRowOrDefault(id) is not { } row || !CanTry(manager, f, row) ||
                !row.IsRoleAction && !Preferences.Current.PvpAutoAbilities ||
                manager->GetAdjustedActionId(Full.Parent(id)) != id || row.TargetArea ||
                id == 43255 && f.Player.CurrentMp < 2000) continue;
            var hurt = row.EffectRange is > 0 and < 25 ? HurtParty(f.Player, row.EffectRange) : f.Hurt;
            var score = int.MaxValue;
            IPlayerCharacter? winner = null;
            for (var i = -1; i < Math.Min(8, party.Length); ++i)
            {
                var mine = i < 0;
                if (mine ? !row.CanTargetSelf : !row.CanTargetParty) continue;
                if (PartyMember(f.Player, i) is not { } ally) continue;
                var hp = Health(ally);
                var edge = mine ? 0 : Edge(f.Player, ally);
                var rank = id is 29431 or 29264 ? (mine ? 200 : 100 - hp) : hp;
                if (rank >= score || edge > row.Range || !PvpHealerSupport.Allow(id, f.Hp, hp, mine, hurt,
                    f.Enemies, edge, self, storage[..CopyStatuses(ally, storage)])) continue;
                if (!mine && (!ActionManager.CanUseActionOnTarget(id, (GameObject*)ally.Address) ||
                    ActionManager.GetActionInRangeOrLoS(id, (GameObject*)f.Player.Address, (GameObject*)ally.Address) != 0))
                    continue;
                if (manager->GetActionStatus(ActionType.Action, id, ally.GameObjectId) != 0) continue;
                (winner, score) = (ally, rank);
            }
            if (winner == null || !SendFull(manager, f, new(id, winner.GameObjectId, 0))) continue;
            nextSupport = f.Now + 650;
            retryFull[id] = f.Now + (id is 29234 or 29431 or 29264 ? 12000 : 1200);
            if (row.AffectsPosition) nextMove = f.Now + 1300;
            return true;
        }
        return false;
    }

    private bool TryLimits(ActionManager* manager, Field f, ReadOnlySpan<uint> self)
    {
        var sheet = data.GetExcelSheet<Skill>();
        foreach (var id in PvpAllLimits.Actions(f.Job))
        {
            if (!f.Combat && !PvpTacticalPolicy.OpeningLimit(id)) continue;
            if (PvpAllLimits.IsLimit(id) && !f.FullGauge || sheet.GetRowOrDefault(id) is not { } row ||
                !CanTry(manager, f, row)) continue;
            var parent = Full.Parent(id);
            if (parent != id && manager->GetAdjustedActionId(parent) != id) continue;
            if (id is 29554 or 39173 or 29469)
            {
                var buff = id == 29554 ? 2863u : id == 39173 ? 4094u : 3052u;
                var effect = f.Player.StatusList.FirstOrDefault(s => s.StatusId == buff);
                if (effect == null || !PvpAllLimits.Finish(id, effect.Param & 255, effect.RemainingTime)) continue;
            }
            if (id == 41498 && row.CanTargetSelf && (f.Hurt >= 2 || f.Hp <= 45) &&
                PvpAllLimits.Allow(id, f.Hp, 0, f.Enemies, f.Hurt, f.Distance, self, []) &&
                SendFull(manager, f, new(id, f.Player.GameObjectId, 0))) return true;
            if (TryOffensiveButton(manager, f, self, id, limit: true)) return true;
            if (waitingForTurn) return true;
        }
        return false;
    }

    private bool TryOffensiveButton(ActionManager* manager, Field f, ReadOnlySpan<uint> self, uint id,
        bool limit = false, ulong executeOn = 0)
    {
        if (data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not { } row || !CanTry(manager, f, row) ||
            !limit && (PvpAllLimits.IsLimit(id) || row.ActionCategory.RowId == 15)) return false;
        var pull = id == War.Blota;
        if (PvpTacticalPolicy.PauseEngage(ShouldAvoidEngage, row.AffectsPosition || Full.Forward(id),
                Full.Retreat(id), pull)) return false;
        var openPull = pull && f.ZoneUse == 18 && Preferences.Current.PvpWarriorFrontlinePull;
        if (pull && ((!openPull && !f.Combat) || f.Distance <= 5 || self.Contains(4284u))) return false;
        if (pull && !openPull && f.ZoneUse == 18 && manager->GetAdjustedActionId(War.Rend) == War.Rend &&
            f.Nearest != null && manager->GetActionStatus(ActionType.Action, War.Rend, f.Nearest.GameObjectId) is 0 or 565)
            return false;
        var useContact = Preferences.Current.PvpAvoidGuarded && PvpGuardPolicy.NeedsEnemy(id, f.Hp, f.Hurt);
        var enemy = (IBattleChara?)(useContact ? f.OpenTarget : f.Nearest);
        if (useContact && f.Nearest != null && f.Nearest != f.OpenTarget &&
            CanFinishGuarded(id, f.Nearest)) enemy = f.Nearest;
        if (useContact && enemy == null) return false;
        if (row.CanTargetHostile && !row.TargetArea)
        {
            if (enemy == null || f.Distance > row.Range + 1) return false;
            // Probe without turning until the resolved action is actually usable.
            enemy = Choose(f.Player, row, f.Visible, true, probe: true, opening: true,
                skipGuard: !limit && !PvpMitigation.BypassesGuard(id), frontlinePull: pull, fullAttack: true,
                only: executeOn, limitField: limit ? f : null);
            if (enemy == null && executeOn == 0 && !pull && !limit && !PvpMitigation.BypassesGuard(id) && !row.AffectsPosition)
                enemy = Choose(f.Player, row, f.Visible, true, probe: true, opening: true, fullAttack: true);
            if (enemy == null) return false;
        }
        else if (!row.CanTargetSelf && !row.TargetArea) return false;
        var distance = enemy == null ? float.PositiveInfinity : Edge(f.Player, enemy);
        Span<uint> buffer = stackalloc uint[64];
        var effects = buffer[..(enemy == null ? 0 : CopyStatuses(enemy, buffer))];
        if (executeOn != 0 && (enemy == null || enemy.GameObjectId != executeOn ||
            !Preferences.Current.PvpAvoidGuarded && !PvpMitigation.CanFocus(id, effects) ||
            !PvpExecution.Lethal(id, PvpTargetPolicy.EffectiveHp(enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage,
                PvpMitigation.DamageTaken(id, effects, self)), self, client.TerritoryType))) return false;
        if (id == 29537 && enemy != null && !enemy.StatusList.Any(s =>
                s.StatusId == 3202 && s.SourceId == f.Player.EntityId))
            for (var i = 0; i < effects.Length; ++i) if (effects[i] == 3202) effects[i] = 0;
        var targetHp = enemy == null ? 0 : Health(enemy);
        if (limit)
        {
            if (!PvpAllLimits.Allow(id, f.Hp, targetHp, f.Enemies, f.Hurt, distance, self, effects,
                    lethalGuard: Preferences.Current.PvpAvoidGuarded && row.CanTargetHostile &&
                        PvpGuardPolicy.Guarded(effects))) return false;
        }
        else
        {
            if (enemy == null || !Full.Utility(id, f.Hp, targetHp, f.Enemies, distance, self, effects)) return false;
            if (id == 41457 && f.Player.StatusList.Any(s => s.StatusId == 4308 && s.RemainingTime > 1.2f) &&
                targetHp > 15) return false;
            if (id == 39189 && manager->GetActionStatus(ActionType.Action, 39185, f.Player.GameObjectId) == 0)
                return false;
            if (id == 29258 && manager->GetAdjustedActionId(29256) != 29256) return false;
            if (id == 39213 && (self.Contains(4102u) || !SummonerStationary() || summonerStand.ElapsedMs < 850))
                return false;
            if (id == 39214 && (SummonerStationary() || !self.Contains(4102u))) return false;
            if (row.CanTargetSelf && !row.CanTargetHostile && !row.TargetArea)
            {
                if (row.EffectRange > 0 && Vector3.Distance(enemy.Position, f.Player.Position) >
                    row.EffectRange + enemy.HitboxRadius) return false;
                if (row.EffectRange == 0 && distance > (f.Job is 20 or 21 or 30 or 34 or 39 or 41 ? 15 : 25))
                    return false;
                if (id is War.Cyclone or War.Wrath or War.Orogeny &&
                    WarriorMovingOut(enemy.GameObjectId, f.Player.HitboxRadius, id)) return false;
            }
            if (row.AffectsPosition || Full.Retreat(id))
            {
                var delta = enemy.Position - f.Player.Position;
                var along = MathF.Sin(f.Player.Rotation) * delta.X + MathF.Cos(f.Player.Rotation) * delta.Z;
                var dot = along / Math.Max(.01f, new Vector2(delta.X, delta.Z).Length());
                if (!Full.Movement(id, distance, f.Hp, targetHp, dot, self.Contains(1345u))) return false;
                if (Full.Forward(id) || id == 29494)
                {
                    var length = id == 29494 ? -15 : id == 29430 ? 10 : 15;
                    var to = f.Player.Position + new Vector3(MathF.Sin(f.Player.Rotation), 0, MathF.Cos(f.Player.Rotation)) * length;
                    if (!TryPvpGround(f.Player.Position, to, Math.Abs(length) + 1, out _)) return false;
                }
            }
        }
        if (row.TargetArea) return FullGround(manager, f, row, enemy);
        var target = f.Player.GameObjectId;
        if (row.CanTargetHostile)
        {
            if (enemy == null || manager->GetActionStatus(ActionType.Action, id, enemy.GameObjectId) is not (0 or 565) ||
                Choose(f.Player, row, f.Visible, true, only: enemy.GameObjectId, frontlinePull: pull,
                    fullAttack: true) == null) return false;
            target = enemy.GameObjectId;
        }
        var before = submitted;
        var origin = f.Player.Position;
        var support = !row.CanTargetHostile && !useContact;
        if (!SendFull(manager, f, new(id, target, enemy?.GameObjectId ?? 0, SupportOnly: support))) return false;
        if (before != submitted)
        {
            if (row.AffectsPosition || Full.Retreat(id)) nextMove = f.Now + 1250;
            if (id is 41506 or 29550)
                (returnPoint, returnUntil, returnAction) = (origin, f.Now + 10000, id == 41506 ? 41507u : 29551u);
            if (id == 29234) retryFull[id] = f.Now + 12000;
            if (id == 39214) retryFull[39213] = f.Now + 3500;
            if (limit && PvpAllLimits.IsLimit(id)) retryFull[id] = f.Now + 3000;
        }
        return true;
    }

    private bool FullGround(ActionManager* manager, Field f, Skill row, IBattleChara? enemy)
    {
        var id = row.RowId;
        if (ActionManager.MemberFunctionPointers.UseActionLocation == null ||
            manager->GetActionStatus(ActionType.Action, id) != 0 || manager->GetAdjustedActionId(id) != id) return false;
        var origin = f.Player.Position;
        var aim = origin;
        switch (id)
        {
            case 29513:
            case Smn.Comet:
                if (enemy == null || Edge(f.Player, enemy) > row.Range) return false;
                var offset = enemy.Position - origin;
                aim += offset * Math.Min(1, (row.Range - .25f) / Math.Max(.1f, offset.Length()));
                break;
            case 41507:
            case 29551:
                if (f.Now >= returnUntil || id != returnAction) return false;
                aim = returnPoint;
                break;
            case 29237: case 29266: case 29267: case 39215: case 29094:
                break;
            default: return false;
        }
        if (!TryPvpGround(origin, aim, Math.Max(1f, row.Range), out var point) || !CanSendFull(manager, f))
            return false;
        if (Preferences.Current.PvpAvoidGuarded && PvpGuardPolicy.NeedsEnemy(id, f.Hp, f.Hurt) &&
            (enemy == null || !GuardAllowsAction(id, enemy.GameObjectId)))
            return false;
        if (id == 29237 && ActionManager.MemberFunctionPointers.GetExtraParamForSummonAction == null) return false;
        var extra = id == 29237 ? ActionManager.GetExtraParamForSummonAction(id) : 0u;
        submitting = true;
        try
        {
            retryFull[id] = f.Now + 1500;
            nextTick = f.Now + 200;
            var seq = manager->LastUsedActionSequence;
            if (!RecordAttempt(manager, id, f.Now, seq,
                manager->UseActionLocation(ActionType.Action, id, 0xE0000000UL, &point, extra, 0)))
            {
                state = $"「{row.Name}」落点未被接受，继续检查其他技能。";
                return true;
            }
            if (row.AffectsPosition) nextMove = f.Now + 1250;
            if (Full.Retreat(id)) returnUntil = 0;
            ++submitted;
            lastCast = f.Now;
            state = $"自动循环中，已提交「{row.Name}」。";
            return true;
        }
        finally { submitting = false; }
    }
}
