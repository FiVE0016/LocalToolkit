using Dalamud.Game.ClientState.Objects.Types;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private static bool HasActiveGuard(IBattleChara enemy) =>
        enemy.StatusList.Any(s => s.StatusId is 3054 or 3673);

    private static bool OwnKuzushi(IBattleChara enemy, uint owner) =>
        enemy.StatusList.Any(s => s.StatusId == 3202 && s.SourceId == owner);

    private bool CanFinishGuarded(uint id, IBattleChara enemy)
    {
        if (objects.LocalPlayer is not { Address: not 0 } player) return false;
        Span<uint> target = stackalloc uint[64], own = stackalloc uint[64];
        var effects = target[..CopyStatuses(enemy, target)];
        return !PvpGuardPolicy.Skip(true, id, enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage,
            effects, own[..CopyStatuses(player, own)], client.TerritoryType,
            id == 29537 && OwnKuzushi(enemy, player.EntityId));
    }

    // Re-read the logical victim at the last check. The native action target
    // can be the player even when the plan is an offensive area attack.
    private bool GuardAllowsAction(uint action, ulong enemyId)
    {
        if (enemyId == 0 || !Preferences.Current.PvpAvoidGuarded || PvpGuardPolicy.RemovesGuard(action))
            return true;
        return objects.SearchById(enemyId) is IBattleChara { Address: not 0, IsDead: false, CurrentHp: > 0 } enemy &&
            (!HasActiveGuard(enemy) || CanFinishGuarded(action, enemy));
    }

    // Wildfire's Detonate button targets self. Only our own mark identifies
    // the enemy, irrespective of which enemy is currently selected.
    private ulong WildfireVictim(uint owner)
    {
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IBattleChara { Address: not 0, IsDead: false, CurrentHp: > 0 } enemy ||
                enemy.EntityId == owner) continue;
            foreach (var status in enemy.StatusList)
                if (status.StatusId == 1323 && status.SourceId == owner)
                    return enemy.GameObjectId;
        }
        return 0;
    }
}
