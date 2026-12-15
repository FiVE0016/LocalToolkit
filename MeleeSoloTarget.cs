namespace LocalToolkit;

/// <summary>Supplies a virtual positioning target only. Never writes the game's target.</summary>
internal sealed class MeleeSoloTarget
{
    private const int SettleMs = 150;
    private readonly HashSet<ulong> cleared = [];
    private ulong pending, lastHard;
    private long since, lastPoll;

    // A missing target alone is not a deliberate clear. The game and other plugins
    // can also drop a selected target during a fight.
    internal void ManualClear(ulong id)
    {
        if (id is 0 or 0xE0000000) id = lastHard;
        if (id is 0 or 0xE0000000 or ulong.MaxValue) return;
        cleared.Add(id);
        pending = lastHard = 0;
    }

    internal void ManualSelect(ulong id) => cleared.Remove(id);
    internal bool IsCleared(ulong id) => cleared.Contains(id);
    // Preserve the cancellation across live option changes. Only the positioning filter changes.
    internal bool Excludes(ulong id, bool includeCleared) => !includeCleared && IsCleared(id);

    internal ulong Poll(ulong current, ulong candidate, bool paused, long now, bool cancelPressed = false,
        bool includeCleared = false)
    {
        var hasTarget = current is not (0 or 0xE0000000);
        if (!hasTarget && cancelPressed) ManualClear(lastHard);
        lastHard = hasTarget ? current : 0;
        if (paused || hasTarget || candidate is 0 or 0xE0000000 or ulong.MaxValue || Excludes(candidate, includeCleared))
        {
            pending = 0;
            return 0;
        }

        // A long interruption is not evidence that the same enemy stayed unique.
        if (candidate != pending || now < lastPoll || now - lastPoll > 1_000)
        {
            pending = candidate;
            since = now;
        }
        lastPoll = now;
        return now - since >= SettleMs ? candidate : 0;
    }

    internal void Reset()
    {
        cleared.Clear();
        pending = lastHard = 0;
        since = lastPoll = 0;
    }
}
