namespace LocalToolkit;

// Feed complete snapshots so one group's arrival produces a single sound.
internal sealed class PvpRadarAlert
{
    private const int ExitMs = 800, CooldownMs = 2000;
    private readonly Dictionary<uint, (long Seen, long Missing)> contacts = new();
    private uint attack;
    private long nextSound;

    internal void Reset()
    {
        contacts.Clear();
        attack = 0;
        nextSound = 0;
    }

    internal bool Observe(long now, uint basic, ReadOnlySpan<uint> enemies)
    {
        if (attack != basic)
        {
            Reset();
            attack = basic;
        }
        if (basic == 0) return false;
        var arrived = false;
        foreach (var id in enemies)
        {
            if (id is 0 or 0xE0000000) continue;
            if (!contacts.TryGetValue(id, out var s) || s.Missing >= 0 && now - s.Missing >= ExitMs)
                arrived = true;
            contacts[id] = (now, -1);
        }
        // Count only observed absence. A stalled frame does not rearm an enemy.
        foreach (var (id, s) in contacts)
        {
            if (s.Seen == now) continue;
            if (s.Missing < 0) contacts[id] = (s.Seen, now);
            else if (now - s.Missing >= ExitMs) contacts.Remove(id);
        }
        // Keep arrivals during cooldown in the snapshot. Never queue a late alert.
        if (!arrived || now < nextSound) return false;
        nextSound = now + CooldownMs;
        return true;
    }
}
