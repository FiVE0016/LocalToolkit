namespace LocalToolkit;

// Framework-thread only. One recent enemy per other member, not one vote
// per packet. Removing a player also removes their previous target.
internal sealed class PvpFocusTracker
{
    internal const int WindowMs = 2000;
    private uint local;
    private readonly Dictionary<uint, (uint Target, long At)> votes = new(8);

    internal void Reset() { local = 0; votes.Clear(); }

    internal void SetParty(uint self, ReadOnlySpan<uint> members)
    {
        if (self is 0 or 0xE0000000) { Reset(); return; }
        if (self != local) { votes.Clear(); local = self; }
        foreach (var id in votes.Keys)
            if (id == self || !members.Contains(id)) votes.Remove(id);
        foreach (var id in members)
            if (id != self && id is not (0 or 0xE0000000)) votes.TryAdd(id, default);
    }

    internal bool IsTeammate(uint source) => votes.ContainsKey(source);

    internal bool Record(long now, uint source, uint target)
    {
        if (target is 0 or 0xE0000000 || target == local || votes.ContainsKey(target) ||
            !votes.TryGetValue(source, out var previous) || now < previous.At) return false;
        votes[source] = (target, now);
        return true;
    }

    internal int Count(long now, uint target)
    {
        if (target is 0 or 0xE0000000) return 0;
        int count = 0;
        foreach (var vote in votes.Values)
            if (vote.Target == target && now >= vote.At && now - vote.At <= WindowMs) count++;
        return count;
    }
}

// Compare actual health with the highest reading in the preceding second.
// A heal reduces the observed drop. Changes to max HP never count as damage.
internal sealed class PvpBurstTracker
{
    private readonly Queue<(long At, uint Hp)> samples = new(16);
    private uint maximum;
    private long last;
    internal int DropPercent { get; private set; }
    internal bool Threatened { get; private set; }

    internal void Reset()
    {
        samples.Clear();
        maximum = 0;
        last = 0;
        DropPercent = 0;
        Threatened = false;
    }

    internal bool Sample(long now, uint hp, uint max)
    {
        if (max != maximum || now < last || now - last > 1000 || hp == 0 || hp > max) Reset();
        if (hp == 0 || hp > max) return false;
        maximum = max;
        last = now;
        while (samples.TryPeek(out var old) && now - old.At > 1000) samples.Dequeue();
        var peak = hp;
        foreach (var sample in samples) peak = Math.Max(peak, sample.Hp);
        samples.Enqueue((now, hp));
        DropPercent = (int)((peak - hp) * 100UL / max);
        return Threatened = DropPercent >= 20 && hp * 100UL <= max * 55UL;
    }
}
