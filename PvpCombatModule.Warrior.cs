using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using War = LocalToolkit.PvpWarriorPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private long nextScream;
    private int warriorLimits;
    private readonly PvpWarriorTiming warriorTiming = new();
    private ulong warriorOwner;
    private long warriorSample, warriorPreviousAt;
    private Dictionary<ulong, float> warriorLatest = new(12), warriorPrevious = new(12);

    private void ResetWarrior()
    {
        warriorOwner = 0;
        warriorSample = warriorPreviousAt = 0;
        warriorLatest.Clear();
        warriorPrevious.Clear();
        warriorTiming.Reset();
    }

    private void SampleWarrior(IPlayerCharacter player, long now)
    {
        if (warriorOwner != player.GameObjectId) ResetWarrior();
        if (warriorOwner != 0 && now - warriorSample < 60) return;
        warriorOwner = player.GameObjectId;
        warriorPreviousAt = warriorSample;
        warriorSample = now;
        (warriorPrevious, warriorLatest) = (warriorLatest, warriorPrevious);
        warriorLatest.Clear();
        var origin = player.Position;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsDead: false, IsTargetable: true, CurrentHp: > 0 } pc ||
                pc.GameObjectId == warriorOwner || !IsDuelOpponent(pc.EntityId)) continue;
            var delta = pc.Position - origin;
            if (delta.LengthSquared() <= 14 * 14)
                warriorLatest[pc.GameObjectId] = Math.Max(0, delta.Length() - pc.HitboxRadius);
        }
    }

    private bool WarriorMovingOut(ulong id, float playerRadius, uint circle)
    {
        if (!warriorPrevious.TryGetValue(id, out var previous) || !warriorLatest.TryGetValue(id, out var current))
            return false;
        var elapsed = warriorSample - warriorPreviousAt;
        return circle != 0 ? PvpWarriorMovement.RiskyCircle(circle, current, previous, elapsed)
            : PvpWarriorMovement.Leaving(Math.Max(0, current - playerRadius), Math.Max(0, previous - playerRadius), elapsed);
    }

    private bool TryWarriorLimit(ActionManager* manager, IPlayerCharacter player, ulong visible, long now, out Plan plan)
    {
        plan = default;
        if (!Preferences.Current.PvpWarriorLimit || !InPvpFight || now < nextScream ||
            (rejectedAction == War.Scream && now < retryRejected) ||
            LimitBreakController.Addresses.Instance.Value == 0) return false;
        var gauge = LimitBreakController.Instance();
        if (gauge == null || gauge->BarUnits == 0 || gauge->CurrentUnits != gauge->BarUnits) return false;
        Span<uint> statuses = stackalloc uint[64];
        if (!War.CanScream(gauge->CurrentUnits, gauge->BarUnits, manager->GetAdjustedActionId(War.Scream),
                statuses[..CopyStatuses(player, statuses)]) || !AllSkills && resolver?.WarriorEnabled() != true ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(War.Scream) is not
                { ActionCategory.RowId: 15, CastType: 3, Range: 12, EffectRange: 12, AffectsPosition: false } row ||
            !IsHostile(row, War.Job, false)) return false;
        Span<War.Contact> contacts = stackalloc War.Contact[48];
        var nearby = contacts[..ScreamContacts(player, contacts)];
        var enemy = Choose(player, row, visible, false, probe: true, screamContacts: nearby);
        if (enemy == null) return false;
        var edge = Math.Max(0, Vector3.Distance(player.Position, enemy.Position) -
            player.HitboxRadius - enemy.HitboxRadius);
        var target = statuses[..CopyEnemyStatuses(enemy, statuses)];
        var guard = target.Contains(3054u) || target.Contains(3673u);
        var aim = enemy.Position - player.Position;
        var multiple = false;
        foreach (var other in nearby)
            if (other.Id != enemy.GameObjectId && War.InSector(new(aim.X, aim.Z), other.Offset))
            { multiple = true; break; }
        if (!War.UseScream(edge, guard, multiple ? 2 : 1, player.CurrentHp, player.MaxHp, ActiveOffset))
        {
            if (Preferences.Current.PvpPreferSelected && enemy.GameObjectId == visible) return false;
            enemy = Choose(player, row, visible, false, radius: 5, probe: true, screamContacts: nearby);
            if (enemy == null) return false;
        }
        if (!AllSkills && !War.Known(resolver!.Recommend(enemy)) ||
            manager->GetActionStatus(ActionType.Action, War.Scream, enemy.GameObjectId) is not (0 or 565) ||
            Choose(player, row, visible, true, only: enemy.GameObjectId) == null ||
            manager->GetActionStatus(ActionType.Action, War.Scream, enemy.GameObjectId) != 0 ||
            !DuelTargetValid(enemy.GameObjectId)) return false;
        plan = new(War.Scream, enemy.GameObjectId, enemy.GameObjectId);
        return true;
    }

    private int ScreamContacts(IPlayerCharacter player, Span<War.Contact> contacts)
    {
        var origin = player.Position;
        var count = 0;
        Span<uint> own = stackalloc uint[64], other = stackalloc uint[64];
        var self = own[..CopyStatuses(player, own)];
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsTargetable: true, IsDead: false, Address: not 0, CurrentHp: > 0 } enemy ||
                enemy.GameObjectId is 0 or 0xE0000000 || enemy.GameObjectId == player.GameObjectId ||
                !IsDuelOpponent(enemy.EntityId)) continue;
            var delta = enemy.Position - origin;
            if (!(delta.LengthSquared() <= 144) ||
                !ActionManager.CanUseActionOnTarget(War.Scream, (GameObject*)enemy.Address)) continue;
            var effects = other[..CopyEnemyStatuses(enemy, other)];
            if (effects.Contains(3021u) || effects.Contains(War.Release) ||
                PvpMitigation.DamageTaken(War.Scream, effects, self) <= 0 || !InPvpSight(enemy)) continue;
            contacts[count++] = new(enemy.GameObjectId, new(delta.X, delta.Z),
                effects.Contains(3054u) || effects.Contains(3673u));
            if (count == contacts.Length) break;
        }
        return count;
    }

    private bool TryWarriorAbilities(ActionManager* manager, IPlayerCharacter player, ulong visible, long now)
    {
        if (!InPvpFight || resolver?.WarriorEnabled() != true) return false;
        var config = Preferences.Current;
        var role = config.PvpAutoRole && !InDuel ? manager->GetAdjustedActionId(PvpAbilityPolicy.RoleSlot) : 0;
        if (role == War.Rampart && PvpAbilityPolicy.RoleSelf(role, player.CurrentHp, player.MaxHp) &&
            !player.StatusList.Any(s => s.StatusId == 4168) && TrySupplement(manager, player, role, now)) return true;
        var gcd = GcdRemaining(manager);
        if (!PvpAbilityPolicy.Weave(gcd) && gcd != 0) return false;
        var actions = data.GetExcelSheet<Skill>();
        if (role == War.FullSwing && now >= nextSupplement.GetValueOrDefault(role) &&
            actions.GetRowOrDefault(role) is { Range: 5, IsRoleAction: true } swing && IsHostile(swing, War.Job, true) &&
            Choose(player, swing, visible, false, probe: true, warriorSwing: true) is { } enemy &&
            manager->GetActionStatus(ActionType.Action, role, enemy.GameObjectId) is 0 or 565 &&
            War.Known(resolver.Recommend(enemy)) &&
            Choose(player, swing, visible, true, only: enemy.GameObjectId, warriorSwing: true) != null &&
            visibleTarget() == visible && TrySupplement(manager, player, role, now, enemy.GameObjectId)) return true;
        if (waitingForTurn) return true;
        // Rampage and Orogeny are centred on self. Neither requires facing a
        // 5y melee target. Only supplement Orogeny in a weave window.
        if (role == War.Rampage && Circle(role, 10)) return true;
        return config.PvpAutoAbilities && PvpAbilityPolicy.Weave(gcd) && resolver.AllowsOrogeny &&
            Circle(War.Orogeny, 6);

        bool Circle(uint id, int radius)
        {
            if (now < nextSupplement.GetValueOrDefault(id) ||
                manager->GetActionStatus(ActionType.Action, id, player.GameObjectId) != 0 ||
                actions.GetRowOrDefault(id) is not { CanTargetSelf: true } attack || attack.EffectRange != radius ||
                actions.GetRowOrDefault(War.HeavySwing) is not { } basic || !IsHostile(basic, War.Job, true) ||
                Choose(player, basic, visible, false, radius, probe: true, warriorCircle: id) is not { } target ||
                !War.Known(resolver.Recommend(target)) || visibleTarget() != visible) return false;
            return TrySupplement(manager, player, id, now, contact: target.GameObjectId);
        }
    }

    private bool FrontlinePull() => Preferences.Current.PvpWarriorFrontlinePull && client.IsPvPExcludingDen &&
        data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(client.TerritoryType)
            is { IsPvpZone: true, TerritoryIntendedUse.RowId: 18 };

    // The normal 5y opener found nobody. Probe ready self-centred follow-ups
    // before considering a ranged pull. Neither probe changes the visible target.
    private IBattleChara? WarriorReach(ActionManager* manager, IPlayerCharacter player, ulong preferred,
        Skill basic, out uint extension)
    {
        extension = 0;
        var combat = condition[ConditionFlag.InCombat];
        var opener = FrontlinePull();
        if (resolver?.WarriorEnabled() != true || !combat && !opener) return null;
        Span<uint> buffer = stackalloc uint[64];
        var effects = buffer[..CopyStatuses(player, buffer)];
        var options = resolver.WarriorOptions();
        var actions = data.GetExcelSheet<Skill>();
        var gcd = GcdRemaining(manager);
        ReadOnlySpan<uint> circles = combat ? [War.Cyclone, War.Wrath] : [];
        foreach (var id in circles)
        {
            if (id == War.Cyclone ? gcd > 0 : gcd != 0 && !PvpAbilityPolicy.Weave(gcd)) continue;
            if (!War.Ready(id, manager->GetAdjustedActionId(War.BaseButton(id)), effects, options) ||
                actions.GetRowOrDefault(id) is not { IsPvP: true, ClassJob.RowId: War.Job, CanTargetSelf: true } row ||
                manager->GetActionStatus(ActionType.Action, id, player.GameObjectId) != 0) continue;
            var enemy = Choose(player, basic, preferred, false, row.EffectRange, probe: true, warriorCircle: id);
            if (enemy == null) continue;
            extension = id;
            return enemy;
        }
        if (!options.Blota || manager->GetAdjustedActionId(War.Blota) != War.Blota ||
            actions.GetRowOrDefault(War.Blota) is not { Range: 15 } pull || !IsHostile(pull, War.Job, true))
            return null;
        var candidate = Choose(player, pull, preferred, true, probe: true, skipGuard: true, frontlinePull: opener);
        if (candidate == null || manager->GetActionStatus(ActionType.Action, War.Blota, candidate.GameObjectId)
                is not (0 or 565)) return null;
        extension = War.Blota;
        return candidate;
    }

    private uint WarriorChoice(ActionManager* manager, IPlayerCharacter player, uint recommendation, uint extension)
    {
        if (!War.Known(recommendation) || resolver?.WarriorEnabled() != true) return 0;
        var expiring = extension == 0 && player.StatusList.Any(s =>
            s.StatusId == 4284 && War.ExpiringChaos(s.RemainingTime));
        if (extension == 0 && !(expiring && recommendation == War.InnerChaos) &&
            !PvpTargetPolicy.WarriorNeedsStep(War.Job, recommendation, true))
            return recommendation;
        var options = resolver.WarriorOptions();
        Span<uint> buffer = stackalloc uint[64];
        var effects = buffer[..CopyStatuses(player, buffer)];
        if (extension != 0)
        {
            var ready = extension == War.Blota
                ? options.Blota && manager->GetAdjustedActionId(War.Blota) == War.Blota
                : War.Ready(extension, manager->GetAdjustedActionId(War.BaseButton(extension)), effects, options);
            return War.Extended(extension, recommendation, condition[ConditionFlag.InCombat], ready,
                extension == War.Blota && FrontlinePull());
        }
        // A manual dash can hold Wrath's button even after an earlier action
        // has transformed. Keep the live chain when the proc is unavailable.
        var gcd = GcdRemaining(manager);
        if (PvpAbilityPolicy.Weave(gcd) && War.Ready(War.Wrath, manager->GetAdjustedActionId(War.Scream), effects, options))
            return War.Wrath;
        if (gcd == 0)
        {
            ReadOnlySpan<uint> steps = [War.InnerChaos, War.Ruination, War.Cyclone];
            foreach (var id in steps)
                if (!(id == War.InnerChaos && expiring) &&
                    War.Ready(id, manager->GetAdjustedActionId(War.BaseButton(id)), effects, options)) return id;
        }
        return expiring && recommendation == War.InnerChaos ? WarriorAttack(manager, player) : recommendation;
    }
}
