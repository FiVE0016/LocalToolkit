using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private IPlayerCharacter? SelectedAlly(IPlayerCharacter player, ulong visible)
    {
        if (!Preferences.Current.PvpPreferSelected || visible is 0 or 0xE0000000 ||
            visible == player.GameObjectId || InDuel || !InPvpFight ||
            objects.SearchById(visible) is not IPlayerCharacter
                { IsDead: false, IsTargetable: true, CurrentHp: > 0, Address: not 0 } pc ||
            pc.GameObjectId != visible) return null;
        if (InParty(pc)) return pc;
        // Only friendly-only heals with native permission can reach other parties.
        return ActionManager.MemberFunctionPointers.ClassifyTarget != null &&
            ActionManager.ClassifyTarget((Character*)pc.Address) != ActionManager.TargetCategory.Enemy ? pc : null;
    }

    private bool InParty(IPlayerCharacter pc)
    {
        for (var i = 0; i < Math.Min(8, party.Length); ++i)
            if (party[i]?.EntityId == pc.EntityId) return true;
        return false;
    }

    // JobDefense and Wrath's supplemental Bravery run outside SelectSupport.
    // Apply the same eligibility rules before spending a shared shield on self.
    private ulong PreferredSupplement(ActionManager* manager, IPlayerCharacter player, Skill row)
    {
        var id = row.RowId;
        if (!row.CanTargetParty || !PvpHealerSupport.Actions(player.ClassJob.RowId).Contains(id) ||
            SelectedAlly(player, visibleTarget()) is not { } ally || !CanAid(player, ally, row) ||
            manager->GetActionStatus(ActionType.Action, id, ally.GameObjectId) != 0) return 0;
        var basic = PvpTargetPolicy.BasicAttack(player.ClassJob.RowId);
        var enemies = 0;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsDead: false, IsTargetable: true, CurrentHp: > 0, Address: not 0 } pc ||
                pc.EntityId == player.EntityId || Edge(player, pc) > 15 ||
                !ActionManager.CanUseActionOnTarget(basic, (GameObject*)pc.Address)) continue;
            enemies = 1;
            break;
        }
        Span<uint> own = stackalloc uint[64], target = stackalloc uint[64];
        return PvpHealerSupport.Allow(id, Health(player), Health(ally), false, 0, enemies, Edge(player, ally),
            own[..CopyStatuses(player, own)], target[..CopyStatuses(ally, target)], preferred: true, offset: ActiveOffset)
            ? ally.GameObjectId : 0;
    }

    private bool SelectedContact(Field f, Skill row, ReadOnlySpan<uint> self)
    {
        if (f.SelectedEnemy is not { } pc) return false;
        var id = row.RowId;
        var offset = pc.Position - f.Player.Position;
        var lateral = offset.X * MathF.Cos(f.Player.Rotation) - offset.Z * MathF.Sin(f.Player.Rotation);
        if (!PvpTargetPolicy.CoversSelected(id, row.TargetArea, Math.Min(row.Range, RotationRange(row.Range)), row.EffectRange,
                offset.Length(), f.Player.HitboxRadius, pc.HitboxRadius, lateral)) return false;
        Span<uint> effects = stackalloc uint[64];
        return PvpMitigation.DamageTaken(id, effects[..CopyEnemyStatuses(pc, effects)], self) > 0 &&
            GuardAllowsAction(id, pc.GameObjectId);
    }

    private bool CanAid(IPlayerCharacter player, IPlayerCharacter ally, Skill row) =>
        !InDuel && ally is { IsDead: false, IsTargetable: true, CurrentHp: > 0, Address: not 0 } &&
        (row.CanTargetParty && InParty(ally) || row.CanTargetAlly && !row.CanTargetHostile) &&
        Edge(player, ally) <= RotationRange(row.Range) &&
        ActionManager.CanUseActionOnTarget(row.RowId, (GameObject*)ally.Address) &&
        ActionManager.GetActionInRangeOrLoS(row.RowId, (GameObject*)player.Address, (GameObject*)ally.Address) == 0;

    // Like AST's direct heals, a selected ally should not be replaced by a
    // plugin's heal stack. A changed target cancels the attempt for this tick.
    private bool? SendSelectedAid(ActionManager* manager, uint id, ulong target)
    {
        if (!RotationEnabled || hasSoftTarget() || visibleTarget() != target ||
            objects.LocalPlayer is not { Address: not 0, IsDead: false } player ||
            SelectedAlly(player, target) is not { } ally ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not { IsPvP: true, TargetArea: false } row ||
            !CanAid(player, ally, row) || manager->GetActionStatus(ActionType.Action, id, target) != 0 ||
            id is 29224 or 29243 or 29247 or 43255 && ally.CurrentHp >= ally.MaxHp)
            return null;
        if (ActionManager.MemberFunctionPointers.UseActionLocation == null)
            return manager->UseAction(ActionType.Action, id, target);
        var position = ally.Position;
        return manager->UseActionLocation(ActionType.Action, id, target, &position, 0, 0);
    }
}
