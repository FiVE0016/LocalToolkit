using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using System.Numerics;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly Dictionary<ulong, PvpFinisherPolicy> finisherHistory = new();
    private uint finisherZone;
    private ulong finisherOwner;

    private void ResetFinisher()
    {
        finisherHistory.Clear();
        finisherZone = 0;
        finisherOwner = 0;
    }

    private void SampleFinisher(IPlayerCharacter player, long now)
    {
        var zone = client.TerritoryType;
        if (!InPvpFight ||
            !PvpMachinistPolicy.FullMode(RotationEnabled, player.ClassJob.RowId, Preferences.Current.PvpMachinistAllAttacks))
        {
            ResetFinisher();
            return;
        }
        if (finisherZone != zone || finisherOwner != player.GameObjectId) ResetFinisher();
        finisherZone = zone;
        finisherOwner = player.GameObjectId;
        var origin = player.Position;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsDead: false, IsTargetable: true, Address: not 0 } candidate ||
                candidate.GameObjectId is 0 or 0xE0000000 || candidate.GameObjectId == finisherOwner ||
                !IsDuelOpponent(candidate.EntityId) ||
                Vector3.DistanceSquared(origin, candidate.Position) > 60 * 60) continue;
            if (!finisherHistory.TryGetValue(candidate.GameObjectId, out var policy))
                finisherHistory.Add(candidate.GameObjectId, policy = new());
            policy.Sample(now, candidate.CurrentHp, candidate.MaxHp);
        }
        foreach (var pair in finisherHistory)
            if (pair.Value.LastSample != now) finisherHistory.Remove(pair.Key);
    }

    private bool CanFinishAtImpact(IBattleChara enemy, long now, double effectiveHp, int allies)
    {
        if (enemy is not IPlayerCharacter) return PvpMachinistPolicy.CanFinish(effectiveHp);
        if (!finisherHistory.TryGetValue(enemy.GameObjectId, out var policy))
            finisherHistory.Add(enemy.GameObjectId, policy = new());
        policy.Sample(now, enemy.CurrentHp, enemy.MaxHp);
        return policy.CanFinish(now, enemy.ShieldPercentage, effectiveHp, allies);
    }
}
