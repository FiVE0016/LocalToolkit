namespace LocalToolkit;

[Flags]
internal enum RadarCue { None = 0, Enter = 1, Exit = 2, Stay = 4, All = Enter | Exit | Stay }

// Compare complete scans, coalescing simultaneous changes of the same kind.
internal sealed class PvpRadarAlert
{
    private const int Interval = 1000;
    private HashSet<uint> previous = new(), current = new();
    private uint previousJob;
    private long lastScan, nextStay;

    internal void Reset()
    {
        previous.Clear();
        current.Clear();
        previousJob = 0;
        lastScan = nextStay = 0;
    }

    internal RadarCue Observe(long now, uint job, ReadOnlySpan<uint> enemies, RadarCue enabled, bool independent)
    {
        if (job == 0 || enabled == RadarCue.None)
        {
            Reset();
            return RadarCue.None;
        }
        if (previousJob != job || now < lastScan) Reset();
        previousJob = job;
        lastScan = now;
        var cues = RadarCue.None;
        current.Clear();
        foreach (var id in enemies)
        {
            if (id is 0 or 0xE0000000) continue;
            if (current.Add(id) && !previous.Contains(id)) cues |= RadarCue.Enter;
        }
        if (!previous.IsSubsetOf(current)) cues |= RadarCue.Exit;
        var stillOccupied = previous.Count != 0 && current.Count != 0;
        // A new arrival does not postpone a heartbeat while others are still in range.
        if (current.Count == 0) nextStay = 0;
        else if (previous.Count == 0) nextStay = now + Interval;
        else if (now >= nextStay)
        {
            cues |= RadarCue.Stay;
            // Keep the cadence under normal frame jitter without replaying missed seconds.
            nextStay += Interval;
            if (nextStay <= now) nextStay = now + Interval;
        }
        (previous, current) = (current, previous);
        cues &= enabled;
        if (independent) return cues;
        // Priority belongs to the occupied interval, including the gaps between
        // one-second sounds. Keep tracking individual IDs so toggling modes is seamless.
        if (stillOccupied && (enabled & RadarCue.Stay) != 0) return cues & RadarCue.Stay;
        return (cues & RadarCue.Enter) != 0 ? RadarCue.Enter : cues;
    }
}
