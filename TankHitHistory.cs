namespace LocalToolkit;

// Per combat only. The effect callback runs after the hit was decided. Use that hit
// solely as a sample for a separate, upcoming attack from the same source.
internal sealed class TankHitHistory(uint player)
{
    internal uint Player { get; } = player;
    private readonly Dictionary<(uint Source, uint Action), Hit> hits = [];
    private readonly record struct Hit(uint Sequence, long At, int Damage, int Gap, int Interval);
    private const int MaxEntries = 256;

    internal static uint Invulnerability(uint job) => job switch
    {
        19 => 30, 21 => 43, 32 => 3638, 37 => 16152, _ => 0
    };

    internal static bool Protected(uint status) => status is 82 or 409 or 810 or 811 or 3255 or 1836;

    internal static long EffectiveHp(uint hp, uint max, int shield) =>
        hp + ((long)max * Math.Clamp(shield, 0, 255) + 99) / 100;

    internal static bool Imminent(float seconds) => seconds is >= 0.10f and <= 1.4f;

    internal static bool FirstBuster(bool allow, bool measured, long effective, uint max, long now, long seen, long at,
        int threshold) =>
        allow && !measured && max > 0 && effective > 0 && effective * 100 <= (long)max * Math.Clamp(threshold, 1, 100) &&
        seen > 0 && now - seen is >= 0 and <= 250 && at - now is >= 100 and <= 1400;

    internal void Record(uint source, uint action, uint sequence, int damage, long now)
    {
        if (source is 0 or 0xE0000000 || source == Player || action == 0 || damage <= 0) return;
        lock (hits)
        {
            var key = (source, action);
            var exists = hits.TryGetValue(key, out var last);
            if (exists && (last.At >= now || sequence != 0 && last.Sequence == sequence)) return;
            if (!exists && hits.Count >= MaxEntries) hits.Remove(hits.MinBy(x => x.Value.At).Key);
            var elapsed = now - last.At;
            var gap = exists && action is 7 or 8 && elapsed is >= 1200 and <= 5000 ? (int)elapsed : 0;
            var interval = gap > 0 && last.Gap > 0 && Math.Abs(gap - last.Gap) <= 300
                ? (gap + last.Gap) / 2 : 0;
            hits[key] = new(sequence, now, damage, gap, interval);
        }
    }

    internal int Cast(uint source, uint action, long now)
    {
        lock (hits)
            return hits.TryGetValue((source, action), out var hit) && now - hit.At is >= 600 and <= 300000
                ? hit.Damage : 0;
    }

    internal int Swing(uint source, uint action, long now)
    {
        lock (hits)
        {
            if (!hits.TryGetValue((source, action), out var hit) || hit.Interval == 0 ||
                now < hit.At || hit.At + hit.Interval - now is < 100 or > 1200) return 0;
            return hit.Damage;
        }
    }
}
