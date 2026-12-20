using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using Skill = Lumina.Excel.Sheets.Action;
using Limits = LocalToolkit.WrathAllianceHealing.Limits;
using Policy = LocalToolkit.AllianceSupportPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PartySupport
{
    internal IJobGauges? Gauges { get; init; }
    private long swiftReservation, lastRaise;
    private uint raisedTarget;
    private (uint Job, int Level) lastHealer;
    private uint[] learned = [];

    // Called from Wrath's normal raise selection as well as our own submission path.
    // Being on cooldown must not hand off an out-of-party raise to a second dispatcher.
    internal bool CanCoordinateAlliance() =>
        framework.IsInFrameworkUpdateThread && client.IsLoggedIn && !client.IsPvP && party.IsAlliance &&
        condition[ConditionFlag.InCombat] && !condition[ConditionFlag.BetweenAreas] &&
        !condition[ConditionFlag.BetweenAreas51] && !paused() && targets.SoftTarget == null && !HasSupportLock() &&
        data.GetExcelSheet<TerritoryType>().GetRowOrDefault(client.TerritoryType) is { } zone &&
        zone.ContentFinderCondition.IsValid && IsAllianceRaid(zone.ContentFinderCondition.Value);

    private (int Priority, float Remaining) CleanseNeed(IPlayerCharacter member)
    {
        if (member.IsDead || member.StatusList is not { } statuses) return default;
        var best = (Priority: 0, Remaining: float.MaxValue);
        var sheet = data.GetExcelSheet<Lumina.Excel.Sheets.Status>();
        foreach (var effect in statuses)
        {
            if (effect.StatusId == 0 || sheet.GetRowOrDefault(effect.StatusId) is not { CanDispel: true } row) continue;
            var seconds = effect.RemainingTime;
            var rank = Policy.CleansePriority(effect.StatusId, row.CanDispel, row.StatusCategory, seconds);
            if (rank > best.Priority || rank == best.Priority && seconds < best.Remaining)
                best = (rank, seconds);
        }
        return best;
    }

    private static bool IsCorrectRecipient(uint spell, IPlayerCharacter ally)
    {
        if (!ally.IsTargetable || ally.Address == 0) return false;
        if (Policy.IsRaise(spell))
            return ally.IsDead && ally.CurrentHp == 0 && !ally.StatusList.Any(s => Policy.NoRaise(s.StatusId));
        if (ally.IsDead || ally.CurrentHp == 0) return false;
        return spell == Policy.Esuna || ally.CurrentHp < ally.MaxHp && TankHealManager.Hold(ally) != true &&
            !ally.StatusList.Any(s => s.StatusId is 373 or 2852);
    }

    private static bool AnotherRaise(IObjectTable table, ulong target)
    {
        foreach (var obj in table.CharacterManagerObjects)
            if (obj is IPlayerCharacter { IsCasting: true } caster && caster.CastTargetObjectId == target &&
                (Policy.IsRaise(caster.CastActionId) || caster.CastActionId is 7523 or 18317))
                return true;
        return false;
    }

    private int Resource(uint spell, ActionManager* manager) => spell switch
    {
        16531 => Gauges?.Get<WHMGauge>().Lily ?? 0,
        189 => Gauges?.Get<SCHGauge>().Aetherflow ?? 0,
        24296 => Gauges?.Get<SGEGauge>().Addersgall ?? 0,
        3570 or 3614 when ActionManager.MemberFunctionPointers.GetCurrentCharges != null =>
            (int)manager->GetCurrentCharges(spell),
        _ => 0,
    };

    private bool CanSend(IPlayerCharacter player, IPlayerCharacter ally, uint id,
        ActionManager* manager, Func<uint, bool, bool, bool> ready)
    {
        if (!Policy.IsSupport(id) || !IsCorrectRecipient(id, ally) ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not
                { CanTargetAlliance: true, CanTargetParty: true, IsPvP: false, CanTargetHostile: false,
                    AffectsPosition: false, TargetArea: false, EffectRange: 0 } skill ||
            skill.DeadTargetBehaviour != (Policy.IsRaise(id) ? 1 : 0) || player.Level < skill.ClassJobLevel ||
            manager->GetAdjustedActionId(id) != id || !InReach(id, player, ally))
            return false;
        var ability = skill.ActionCategory.RowId == 4;
        return manager->GetActionStatus(ActionType.Action, id, ally.GameObjectId, ability, true) == 0 &&
            ready(id, ability, false);
    }

    private uint ChooseHeal(IPlayerCharacter player, IPlayerCharacter ally, bool moving, ActionManager* manager,
        Func<uint, bool, bool, bool> ready)
    {
        var basic = AllianceSpell(player.ClassJob.RowId, player.Level);
        if (!preferences.Current.AllianceExtraHeals)
            return !moving && CanSend(player, ally, basic, manager, ready) ? basic : 0;
        var hp = (int)((100UL * ally.CurrentHp + ally.MaxHp - 1) / ally.MaxHp);
        bool regen = false, shield = false;
        foreach (var status in ally.StatusList)
        {
            if (status.RemainingTime is > 0 and <= 2) continue;
            regen |= Policy.IsRegen(status.StatusId);
            shield |= Policy.IsShield(status.StatusId);
        }
        foreach (var id in learned)
        {
            if (!Policy.OfferHeal(id, hp, Resource(id, manager), regen, shield, moving)) continue;
            if (id is 37015 or 24291 &&
                manager->GetAdjustedActionId(id == 37015 ? 185u : 24284u) != id) continue;
            if (CanSend(player, ally, id, manager, ready)) return id;
        }
        return 0;
    }

    private bool PlanAllianceSupport(IPlayerCharacter player, WrathAllianceHealing rotation,
        Func<uint, bool, bool, bool> ready, Limits limits, ActionManager* manager, long now)
    {
        var map = AgentMap.Instance();
        if (map == null) return SkipAlliance("移动状态");
        var moving = map->IsPlayerMoving;
        var config = preferences.Current;
        var job = player.ClassJob.RowId;
        if (lastHealer != (job, player.Level))
        {
            lastHealer = (job, player.Level);
            learned = Policy.Spells(job, player.Level);
            swiftReservation = lastRaise = 0;
            raisedTarget = 0;
        }
        var swift = player.StatusList.Any(s => s.StatusId == 167);
        var protectBuff = swift || player.StatusList.Any(s => s.StatusId == 1217);
        var allowCleanse = config.AllianceCleanse && rotation.CleanseEnabled && learned.Contains(Policy.Esuna);
        var raiseId = Array.Find(learned, Policy.IsRaise);
        var allowRaise = config.AllianceRaise && raiseId != 0 && player.CurrentMp >= 6400 &&
            (lastRaise == 0 || now - lastRaise >= 4000) && WrathTankTargetAdapter.CanRaiseAlliance(rotation);
        var reserveSwift = RaisePolicy.Preference(config) == false;
        if (reserveSwift) swiftReservation = 0;
        var swiftReady = Policy.CanPrepareSwiftcast(reserveSwift, allowRaise, swift, player.Level) &&
            now >= swiftReservation &&
            ready(Policy.Swiftcast, true, true) && manager->GetAdjustedActionId(Policy.Swiftcast) == Policy.Swiftcast &&
            manager->GetActionStatus(ActionType.Action, Policy.Swiftcast, player.GameObjectId) == 0;
        var requireSwift = allowRaise && rotation.RequireSwift;

        IPlayerCharacter? cleanse = null, raise = null;
        int cleanseRank = 0, raiseRank = int.MaxValue;
        float remaining = float.MaxValue;
        uint healId = 0;
        var threshold = config.AllianceHealingThreshold;
        var heal = SelectAllianceTarget(player, limits, threshold, ally =>
        {
            if (protectBuff) return false;
            var choice = ChooseHeal(player, ally, moving, manager, ready);
            if (choice == 0) return false;
            healId = choice;
            return true;
        }, ally =>
        {
            if (ally.IsDead)
            {
                if (!allowRaise || !IsCorrectRecipient(raiseId, ally)) return;
                var rank = Policy.RaiseOrder(ally.ClassJob.RowId);
                if (rank >= raiseRank || !Policy.CanRaise(player.CurrentMp, rotation.TimeDead(ally.GameObjectId).TotalSeconds,
                    raisedTarget == ally.EntityId && now - lastRaise < 12000, AnotherRaise(objects, ally.GameObjectId),
                    swift, swiftReady, requireSwift, moving) ||
                    !CanSend(player, ally, raiseId, manager, ready)) return;
                raise = ally;
                raiseRank = rank;
                return;
            }
            if (!allowCleanse) return;
            var need = CleanseNeed(ally);
            if (need.Priority == 0 || need.Priority < cleanseRank ||
                need.Priority == cleanseRank && need.Remaining >= remaining ||
                !CanSend(player, ally, Policy.Esuna, manager, ready)) return;
            cleanse = ally;
            cleanseRank = need.Priority;
            remaining = need.Remaining;
        });

        var elapsed = DelayElapsed(heal?.GameObjectId ?? 0, now, limits.Delay);
        if (selectionReason.Length != 0) return SkipAlliance(selectionReason);
        if (!rotation.InQueueWindow(limits.QueueWindow)) return SkipAlliance("等待公共冷却");
        if (now < swiftReservation && !swift && cleanseRank != 2) return true;
        var urgent = heal != null && Policy.IsEmergency(heal.CurrentHp, heal.MaxHp);
        switch (Policy.Choose(cleanseRank == 2, urgent, raise != null, cleanse != null, heal != null))
        {
            case Policy.Task.LethalCleanse:
            case Policy.Task.Cleanse:
                if (cleanse == null || CleanseNeed(cleanse).Priority == 0) return false;
                return SubmitAlliance(player, cleanse, Policy.Esuna, manager, now);
            case Policy.Task.Raise:
                if (raise == null || !WrathTankTargetAdapter.CanRaiseAlliance(rotation) ||
                    AnotherRaise(objects, raise.GameObjectId)) return false;
                if (swiftReady)
                {
                    if (manager->ActionQueued || HasSupportLock() ||
                        !manager->UseAction(ActionType.Action, Policy.Swiftcast, player.GameObjectId)) return false;
                    swiftReservation = now + 1600;
                    return true;
                }
                return SubmitAlliance(player, raise, raiseId, manager, now);
            case Policy.Task.UrgentHeal:
            case Policy.Task.Heal:
                if (!elapsed) return SkipAlliance("治疗延迟");
                if (heal == null || !Eligible(player, heal, threshold)) return false;
                return SubmitAlliance(player, heal, healId, manager, now);
            default:
                return SkipAlliance(protectBuff ? "保留咏唱增益" : eligibleAlliance != 0 ? "无可用技能或目标不可达" :
                    seenAlliance == 0 ? "外队不可见" : "未达阈值");
        }
    }
}
