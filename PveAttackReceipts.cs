namespace LocalToolkit;

// A late receiver may finish after a logout, zone change or toggle. It only ever
// updates its own session, even if the same entity ID is immediately reused.
internal sealed class PveAttackReceipts
{
    private volatile Session? active;
    internal void SetPlayer(uint entityId)
    {
        if (entityId is 0 or 0xE0000000) active = null;
        else if (active?.Player != entityId) active = new(entityId);
    }

    internal Session? Watch(uint source) => active is { } s && s.Player == source ? s : null;
    internal ulong RecentTarget(long now) => active?.RecentTarget(now) ?? 0;
    internal void ClearTarget() => active?.ClearTarget();
    internal int Hits => active is { } s ? Volatile.Read(ref s.Hits) : 0;
    internal long Damage => active is { } s ? Volatile.Read(ref s.Damage) : 0;

    // Normal, blocked or parried damage to the recipient. Skip return effects,
    // immunity and absorption. The high byte is valid only with the extension bit.
    internal static int DamageValue(byte type, byte flags, ushort value, byte high) =>
        type is 3 or 5 or 6 && (flags & (0x80 | 0x20 | 0x10 | 0x06)) == 0
            ? value + ((flags & 0x40) != 0 ? high << 16 : 0) : 0;

    internal sealed class Session(uint player)
    {
        internal uint Player => player;
        internal int Hits;
        internal long Damage;
        private readonly uint[] recent = new uint[16];
        private int cursor;
        private long lastAttack, lastSkill;
        private ulong target;

        internal ulong RecentTarget(long now)
        {
            lock (recent) return now - lastSkill is >= 0 and <= 3500 ? target : 0;
        }

        internal void ClearTarget()
        {
            lock (recent) target = 0;
        }

        internal void Receive(long now, uint action, uint sequence, ulong primary, ReadOnlySpan<(ulong Id, int Damage)> hits)
        {
            if (action == 0) return;
            long damage = 0;
            ulong selected = 0;
            foreach (var (id, amount) in hits)
            {
                if (amount <= 0 || id is 0 or 0xE0000000 or ulong.MaxValue || id == player) continue;
                damage += amount;
                // A self-centred AoE has no enemy primary. Never guess from the
                // first splash target, or switch to a secondary when the primary missed.
                if (id == primary || (hits.Length == 1 && (primary is 0 or 0xE0000000 || primary == player)))
                    selected = id;
            }
            if (damage == 0) return;
            lock (recent)
            {
                if (sequence != 0)
                {
                    if (Array.IndexOf(recent, sequence) >= 0) return;
                    recent[cursor] = sequence;
                    cursor = (cursor + 1) % recent.Length;
                }
                if (action is 7 or 8)
                {
                    // Server auto-attacks need no client request sequence. Count one
                    // swing per receipt, even when it contains multiple damage effects.
                    if (sequence == 0 && Hits > 0 && now - lastAttack < 100) return;
                    lastAttack = now;
                    Damage += damage;
                    Hits++;
                }
                else if (selected != 0 && now >= lastSkill)
                {
                    target = selected;
                    lastSkill = now;
                }
            }
        }
    }
}
