namespace LocalToolkit;

// One observation belongs to one spawn. Use exact HP, never a rounded percentage.
internal readonly record struct FloorSample(uint BaseId, uint NameId, int Slot, uint MaxHp, uint Hp);

internal sealed class PveHpFloor
{
    private const int Settle = 900;
    private const int WatchGap = 6_000;
    private const int Recheck = 15_000;
    private readonly Dictionary<ulong, Observation> observations = [];
    private readonly List<ulong> expired = [];
    internal HashSet<ulong> Locked { get; } = [];

    // An effect on the attacker, absorption, partial immunity, heals and misses are not hits.
    internal static bool HitEffect(byte type, byte flags, ushort value, byte high) =>
        (flags & 0x80) == 0 && (type == 7 || type is 3 or 5 or 6 && (flags & 0x06) == 0 &&
            (value != 0 || (flags & 0x40) != 0 && high != 0 || (flags & 0x10) != 0));

    internal static bool Eligible(uint hp, uint max, uint shield, bool dummy) =>
        !dummy && max > 0 && hp > 0 && hp < max && shield == 0;

    // Same encounter-specific cutoffs as the installed Wrath 1.0.4.29. Never use its
    // pending HP prediction or apply a percentage globally to other enemies.
    internal static bool AtLimit(uint territory, uint baseId, uint hp, uint max) =>
        max > 0 && (hp == 0 || (territory, baseId) switch
        {
            (887, 11338) => 4UL * hp < max,
            (1323, 19287 or 19288) => hp <= 1,
            _ => false,
        });

    internal void Hit(ulong id, FloorSample sample, uint sequence, long now)
    {
        if (!observations.TryGetValue(id, out var entry) || entry.Sample != sample ||
            now - entry.Last > (entry.Confirmed ? 2 * Recheck : WatchGap))
        {
            if (entry == null && observations.Count >= 64) return;
            Locked.Remove(id);
            observations[id] = new(sample, sequence, now);
            return;
        }
        // Count independent, spaced impacts. A raid burst or a multi-hit packet is not a plateau.
        if (now - entry.Last < 350 || sequence != 0 && (sequence == entry.Sequence ||
            sequence == entry.Previous || sequence == entry.Initial)) return;
        entry.Last = now;
        entry.Previous = entry.Sequence;
        entry.Sequence = sequence;
        if (entry.Confirmed)
        {
            // The first impact after a quiet recheck closes the window until HP actually moves.
            Locked.Add(id);
            return;
        }
        ++entry.Hits;
        if (entry.CheckAt == 0 && (sample.Hp == 1 ? now - entry.First >= 900 :
            entry.Hits >= 3 && now - entry.First >= 2_400))
            entry.CheckAt = now + Settle;
    }

    internal void Refresh(long now, Func<ulong, FloorSample?> read)
    {
        expired.Clear();
        foreach (var (id, entry) in observations)
        {
            var quiet = now - entry.Last;
            if (quiet > (entry.Confirmed ? 2 * Recheck : WatchGap) || read(id) != entry.Sample)
            {
                expired.Add(id);
                Locked.Remove(id);
                continue;
            }
            if (entry.CheckAt != 0 && now >= entry.CheckAt)
                entry.Confirmed = true;
            if (!entry.Confirmed) continue;
            // There is no generic "phase ended" event. With no other attackers allow the
            // regular rotation to test again, without submitting a probe skill ourselves.
            if (quiet >= Recheck) Locked.Remove(id);
            else Locked.Add(id);
        }
        foreach (var id in expired) observations.Remove(id);
    }

    internal bool Matches(ulong id, FloorSample sample) =>
        Locked.Contains(id) && observations.TryGetValue(id, out var entry) && entry.Sample == sample;

    internal void Reset()
    {
        observations.Clear();
        Locked.Clear();
    }

    private sealed class Observation(FloorSample sample, uint sequence, long now)
    {
        internal readonly FloorSample Sample = sample;
        internal readonly long First = now;
        internal long Last = now;
        internal readonly uint Initial = sequence;
        internal uint Previous;
        internal uint Sequence = sequence;
        internal int Hits = 1;
        internal long CheckAt;
        internal bool Confirmed;
    }
}

internal struct LostThreat
{
    private ulong enemy, victim;
    private long first, last;

    internal bool Sustained(ulong id, ulong target, long now)
    {
        if (id != enemy || target != victim || now - last > 600)
            (enemy, victim, first) = (id, target, now);
        last = now;
        return now - first >= 1_200;
    }
}
