namespace LocalToolkit.MovementCast;

internal static class RebornCastBudget
{
    internal static float Evaluate(float maxCastTime, bool cancelForMechanic, bool movementRequested)
    {
        if (cancelForMechanic)
            return 0;

        // A zero budget also occurs with the instant-only preset. Only accept it
        // while Reborn is requesting movement or holding casts during movement.
        if (maxCastTime == 0 && movementRequested)
            return 0;

        return float.IsFinite(maxCastTime) && maxCastTime > 0 ? maxCastTime : float.MaxValue;
    }
}
