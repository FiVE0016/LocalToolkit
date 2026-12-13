using Dalamud.Game.ClientState.Objects.Types;

namespace LocalToolkit;

internal readonly record struct TankStance(uint ActionId, uint StatusId);

internal static class TankActions
{
    internal static bool TryGetStance(uint jobId, out TankStance stance)
    {
        stance = jobId switch
        {
            1 or 19 => new(28, 79),     // Gladiator / Paladin
            3 or 21 => new(48, 91),     // Marauder / Warrior
            32 => new(3629, 743),       // Dark Knight
            37 => new(16142, 1833),     // Gunbreaker
            _ => default,
        };
        return stance.ActionId != 0;
    }

    internal static bool HasStance(IBattleChara player, TankStance stance)
    {
        foreach (var status in player.StatusList)
            if (status.StatusId == stance.StatusId)
                return true;
        return false;
    }
}
