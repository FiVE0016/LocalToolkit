using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed unsafe partial class PartySupport
{
    private static bool IsLockedEnemy(ulong locked, ulong current, IBattleChara? target) =>
        locked is not (0 or DefaultTarget or ulong.MaxValue) && locked == current &&
        target is { Address: not 0, IsTargetable: true, IsDead: false, CurrentHp: > 0 } &&
        target.GameObjectId == locked && (target.StatusFlags & StatusFlags.Hostile) != 0;

    internal bool IsAllianceEnemyLock(ulong locked) =>
        locked != 0 && preferences.Current.AllianceHealing && framework.IsInFrameworkUpdateThread &&
        client.IsLoggedIn && !client.IsPvP && party.IsAlliance && condition[ConditionFlag.InCombat] &&
        IsLockedEnemy(locked, currentLock(), targets.Target as IBattleChara) &&
        objects.LocalPlayer is { IsDead: false, Address: not 0 } player &&
        AllianceSpell(player.ClassJob.RowId, player.Level) != 0 &&
        data.GetExcelSheet<TerritoryType>().GetRowOrDefault(client.TerritoryType) is { } zone &&
        zone.ContentFinderCondition.IsValid && IsAllianceRaid(zone.ContentFinderCondition.Value);

    // The hostile lock applies to damage only. Never substitute an ally for an attack.
    internal bool KeepAllianceHealRecipient(Skill skill, ulong requested, ulong locked)
    {
        if (requested is 0 or DefaultTarget or ulong.MaxValue || requested == locked ||
            !IsAllianceEnemyLock(locked) || objects.LocalPlayer is not { } player ||
            objects.SearchById(requested) is not IPlayerCharacter { Address: not 0, IsTargetable: true } ally ||
            ally.GameObjectId != requested || (ally.StatusFlags & StatusFlags.Hostile) != 0) return false;
        var own = requested == player.GameObjectId || (ally.StatusFlags & StatusFlags.PartyMember) != 0;
        if (!own && (!skill.CanTargetAlliance || !submitting && (ally.StatusFlags & StatusFlags.AllianceMember) == 0))
            return false;
        if (AllianceSupportPolicy.IsRaise(skill.RowId))
            return ally.IsDead && skill.DeadTargetBehaviour == 1 && !skill.IsPvP;
        return !ally.IsDead && ally.CurrentHp > 0 && ValidPartySkill(skill) &&
            (skill.RowId == AllianceSupportPolicy.Esuna || SingleHeal(player.ClassJob.RowId, skill.RowId));
    }
}
