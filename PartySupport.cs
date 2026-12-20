using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

// The visible target is never written here. Each automated spell gets its own recipient.
internal sealed unsafe partial class PartySupport(ToolboxPreferences preferences, IFramework framework, IClientState client,
    ICondition condition, IObjectTable objects, ITargetManager targets, IPartyList party, IDataManager data,
    IPluginLog log, Func<ulong> currentLock, Func<bool> paused)
{
    private const ulong DefaultTarget = 0xE0000000;
    private long nextCheck, nextError;
    private bool submitting;
    private static readonly uint[] Paladin = [7382], Warrior = [16464], Bard = [3561], Summoner = [25830],
        DarkKnight = [7393, 25754], BlueMage = [18315], Gunbreaker = [25758, 16161, 16151], Dancer = [16006];

    internal static uint[] Buffs(uint job) => job switch
    {
        19 => Paladin, 21 => Warrior, 23 => Bard, 27 => Summoner, 32 => DarkKnight,
        36 => BlueMage, 37 => Gunbreaker, 38 => Dancer, _ => [],
    };

    internal static bool HasEffect(uint action, uint status) => action switch
    {
        7382 => status is 1174 or 2020, 16464 => status == 1858, 3561 => status == 866,
        7393 => status == 1178, 25754 => status == 2682, 16151 => status == 1835,
        16161 or 25758 => status is 1840 or 2683 or 2684 or 2685,
        25830 => status is 2704 or 2705, 16006 => status == 1824, 18315 => status == 2119,
        _ => false,
    };

    private static uint BasicHeal(uint job) => job switch
    {
        6 or 24 => 120, 28 => 190, 33 => 3594, 40 => 24284, _ => 0,
    };

    private static bool SingleHeal(uint job, uint id) => job switch
    {
        6 or 24 => id is 120 or 135 or 137 or 140 or 3570 or 7432 or 16531 or 25861,
        28 => id is 185 or 189 or 190 or 7434 or 25867 or 37015,
        33 => id is 3594 or 3595 or 3610 or 3614 or 16556 or 25873,
        40 => id is 24284 or 24291 or 24296 or 24303 or 24305 or 24317,
        _ => false,
    };

    private static bool ValidPartySkill(Skill skill) =>
        !skill.IsPvP && skill.CanTargetParty && !skill.CanTargetHostile && !skill.TargetArea &&
        !skill.AffectsPosition && skill.DeadTargetBehaviour == 0;

    internal bool Active(ulong locked) => locked != 0 && Ally(locked) != null;

    private IPlayerCharacter? Ally(ulong id)
    {
        if (!preferences.Current.PartySupportPriority || !framework.IsInFrameworkUpdateThread ||
            !client.IsLoggedIn || client.IsPvP || id == 0 || currentLock() != id ||
            targets.Target is not IPlayerCharacter { Address: not 0, IsDead: false, IsTargetable: true, CurrentHp: > 0 } ally ||
            ally.GameObjectId != id || (ally.StatusFlags & StatusFlags.Hostile) != 0 ||
            objects.LocalPlayer is not { IsDead: false, Address: not 0 } player || ally.EntityId == player.EntityId)
            return null;
        for (var i = 0; i < Math.Min(8, party.Length); i++)
            if (party[i]?.EntityId == ally.EntityId)
                return ally;
        return null;
    }

    internal bool CanFocusHeal(ulong id)
    {
        if (Ally(id) is not { } ally || objects.LocalPlayer is not { } player)
            return false;
        var heal = BasicHeal(player.ClassJob.RowId);
        return heal != 0 && InReach(heal, player, ally);
    }

    private static bool InReach(uint id, IPlayerCharacter player, IPlayerCharacter ally) =>
        ActionManager.MemberFunctionPointers.CanUseActionOnTarget != null &&
        ActionManager.MemberFunctionPointers.GetActionInRangeOrLoS != null &&
        ActionManager.CanUseActionOnTarget(id, (GameObject*)ally.Address) &&
        ActionManager.GetActionInRangeOrLoS(id, (GameObject*)player.Address, (GameObject*)ally.Address) == 0;

    // A party lock permits the original hostile recipient, not an attack on the ally.
    // Keep raises, dispels, movement, self-defence and persistent links on their original recipients.
    internal ulong Route(Skill skill, ulong requested, ulong locked)
    {
        if (skill.CanTargetHostile && !skill.CanTargetParty && !skill.CanTargetSelf && !skill.TargetArea)
            return requested == locked || requested is 0 or DefaultTarget ? ulong.MaxValue : requested;
        if (!ValidPartySkill(skill) || requested == locked || Ally(locked) is not { } ally ||
            objects.LocalPlayer is not { } player)
            return requested;
        var job = player.ClassJob.RowId;
        var id = skill.RowId;
        var heal = SingleHeal(job, id) && ally.CurrentHp < ally.MaxHp && TankHealManager.Hold(ally) != true;
        var buff = id is not (16006 or 3561) && Buffs(job).Contains(id) && !AlreadyCovered(ally, id);
        return (heal || buff) && InReach(id, player, ally) ? locked : requested;
    }

    internal bool Prioritize(uint actionId, ulong routed)
    {
        if (Ally(routed) is not { } ally || objects.LocalPlayer is not { } player)
            return false;
        var job = player.ClassJob.RowId;
        if (!(SingleHeal(job, actionId) && ally.CurrentHp < ally.MaxHp && TankHealManager.Hold(ally) != true) &&
            !(Buffs(job).Contains(actionId) && !AlreadyCovered(ally, actionId)))
            return false;
        var manager = ActionManager.Instance();
        return ActionManager.MemberFunctionPointers.GetActionStatus != null &&
            manager != null && InReach(actionId, player, ally) &&
            manager->GetActionStatus(ActionType.Action, actionId, routed) == 0;
    }

    private static bool AlreadyCovered(IPlayerCharacter ally, uint id)
    {
        foreach (var status in ally.StatusList)
            if (HasEffect(id, status.StatusId)) return true;
        return false;
    }

    internal bool BeforeBossAttack(uint actionId, ulong requested)
    {
        if (!preferences.Current.PartySupportPriority || !Active(currentLock()) || requested == currentLock() ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(actionId) is not { CanTargetHostile: true, IsPvP: false })
            return false;
        return TryBuff();
    }

    // Called only inside a running Wrath rotation or immediately before a BossMod automatic attack.
    // Only an accepted request takes this tick. Failed/blocked attempts yield to the original rotation.
    internal bool TryBuff()
    {
        var now = Environment.TickCount64;
        if (submitting || now < nextCheck || !preferences.Current.PartySupportPriority) return false;
        try
        {
            var id = currentLock();
            if (id == 0 || Ally(id) is not { } ally || objects.LocalPlayer is not { } player ||
                !condition[ConditionFlag.InCombat] || paused() || targets.SoftTarget != null ||
                condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
                condition[ConditionFlag.Casting] || player.IsCasting || condition[ConditionFlag.Mounted] ||
                condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] ||
                condition[ConditionFlag.WatchingCutscene78])
                return false;
            var candidates = Buffs(player.ClassJob.RowId);
            if (candidates.Length == 0 || ActionManager.MemberFunctionPointers.GetAdjustedActionId == null ||
                ActionManager.MemberFunctionPointers.GetActionStatus == null || ActionManager.MemberFunctionPointers.UseAction == null)
                return false;
            var manager = ActionManager.Instance();
            if (manager == null || manager->ActionQueued || manager->AnimationLock > 0 || manager->AreaTargetingActionId != 0)
                return false;
            nextCheck = now + 150;
            foreach (var spell in candidates)
            {
                if (AlreadyCovered(ally, spell)) continue;
                // Do not cancel an existing dance partnership or recast a locked transformation.
                if (spell == 16006 && player.StatusList.Any(s => s.StatusId is 1823 or 1824)) continue;
                if (spell == 25830 && manager->GetAdjustedActionId(25822) != spell) continue;
                if (spell == 18315)
                {
                    var map = AgentMap.Instance();
                    if (map == null || map->IsPlayerMoving || condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61])
                        continue;
                }
                if (data.GetExcelSheet<Skill>().GetRowOrDefault(spell) is not { } skill || !ValidPartySkill(skill) ||
                    player.Level < skill.ClassJobLevel || manager->GetAdjustedActionId(spell) != spell ||
                    !InReach(spell, player, ally) || manager->GetActionStatus(ActionType.Action, spell, id) != 0)
                    continue;
                if (manager->ActionQueued || currentLock() != id || targets.Target?.GameObjectId != id) return false;
                nextCheck = now + 1200;
                submitting = true;
                try
                {
                    if (!manager->UseAction(ActionType.Action, spell, id)) return false;
                    log.Debug("[队友支援] 已请求技能 {Action}。", spell);
                    return true;
                }
                finally { submitting = false; }
            }
        }
        catch (Exception ex)
        {
            nextCheck = now + 1500;
            if (now >= nextError)
            {
                nextError = now + 10000;
                log.Warning("队友支援暂不可用。{Error}", DiagnosticPrivacy.Error(ex));
            }
        }
        return false;
    }
}
