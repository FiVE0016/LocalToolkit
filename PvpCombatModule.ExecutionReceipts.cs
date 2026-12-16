using FFXIVClientStructs.FFXIV.Client.Game;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private bool SubmitExecution(ActionManager* manager, Field f, ReadOnlySpan<uint> self, uint action, ulong target)
    {
        using var receipt = stats.TrackExecution(f.Now, action);
        return TryOffensiveButton(manager, f, self, action, executeOn: target);
    }
}
