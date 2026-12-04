using FFXIVClientStructs.FFXIV.Client.Game;

namespace LocalToolkit.MovementCast;

internal static unsafe class CastTiming
{
    internal static int GetMilliseconds(ActionManager* manager, ActionType type, uint id, bool resolveUpgrade)
    {
        if (manager == null || id == 0 || type != ActionType.Action)
            return 0;

        if (resolveUpgrade && type == ActionType.Action)
            id = manager->GetAdjustedActionId(id);

        // Swiftcast, Dualcast and job-specific procs can make a normally hard-cast action instant.
        // Wrath uses IDs from one million for its private hotbar actions and item proxies.
        // If one did not resolve into a client action, leave its normal handling alone.
        return id is 0 or >= 1_000_000 ? 0 : ActionManager.GetAdjustedCastTime(type, id, applyProcs: true);
    }
}
