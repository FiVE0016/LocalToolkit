namespace LocalToolkit.MovementCast;

// Observe accepted, attributable cast starts. A rejected button press is not a cast start.
internal sealed class RetryGuard
{
    private sealed class History
    {
        internal long LastEarlyEnd;
        internal int Streak;
        internal long HoldUntil;
    }

    private readonly Dictionary<string, History> histories = new();
    private Pending? pending;
    private readonly record struct Pending(string Source, uint Id, ushort Sequence, long Start, int Planned);
    internal long LatestHoldUntil { get; private set; }
    internal int Episodes { get; private set; }
    internal int ConfirmedStarts { get; private set; }
    internal int EarlyEnds { get; private set; }

    internal void Clear()
    {
        pending = null;
        histories.Clear();
        LatestHoldUntil = 0;
    }

    internal void Start(string source, uint id, ushort seq, long now, int planned)
    {
        if (planned < 800) return;
        ConfirmedStarts++;
        pending = new(source, id, seq, now, planned);
    }

    internal void Observe(uint id, ushort seq, bool isCasting, long now)
    {
        if (pending is not { } cast || (isCasting && cast.Id == id && cast.Sequence == seq)) return;
        pending = null;
        var elapsed = now - cast.Start;
        if (elapsed < 0 || elapsed > Math.Min(500, cast.Planned / 2)) return;
        EarlyEnds++;
        if (!histories.TryGetValue(cast.Source, out var history))
            histories.Add(cast.Source, history = new());
        history.Streak = now - history.LastEarlyEnd <= 4000 ? Math.Min(5, history.Streak + 1) : 1;
        history.LastEarlyEnd = now;
        if (history.Streak < 2) return;
        // Give movement and server action state a chance to settle. Only the offending source
        // backs off, and its instant actions remain usable throughout.
        history.HoldUntil = now + Math.Min(2400, 600 << (history.Streak - 2));
        LatestHoldUntil = Math.Max(LatestHoldUntil, history.HoldUntil);
        Episodes++;
    }

    internal bool Blocks(string source, long now)
        => histories.TryGetValue(source, out var h) && now < h.HoldUntil;
}
