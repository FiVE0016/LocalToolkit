namespace LocalToolkit;

// Only hold pending requests briefly. Never retain character objects, names, or native pointers.
internal sealed class AllianceHealReceipts
{
    private readonly record struct Request(long At, uint Caster, uint Spell, uint Target, uint Sequence);
    private readonly List<Request> pending = new(4);
    private readonly Dictionary<uint, (uint Caster, long Until)> follow = [];
    private int submitted, confirmed, cleanseSubmitted, cleanseConfirmed, raiseSubmitted, raiseConfirmed;
    internal int CleanseSubmitted => Volatile.Read(ref cleanseSubmitted);
    internal int CleanseConfirmed => Volatile.Read(ref cleanseConfirmed);
    internal int RaiseSubmitted => Volatile.Read(ref raiseSubmitted);
    internal int RaiseConfirmed => Volatile.Read(ref raiseConfirmed);
    private static long Lifetime(uint spell) => AllianceSupportPolicy.IsRaise(spell) ? 12000 : 5000;
    private uint lastSequence;
    private long lastReceipt;
    private uint caster;
    private long watchUntil;

    internal int Submitted => Volatile.Read(ref submitted);
    internal int Confirmed => Volatile.Read(ref confirmed);
    internal bool Watching(uint source) => source != 0 && Volatile.Read(ref caster) == source &&
        Environment.TickCount64 <= Volatile.Read(ref watchUntil);

    internal void Submit(long now, uint caster, uint spell, uint target, uint sequence)
    {
        lock (pending)
        {
            ExpireLocked(now);
            pending.Add(new(now, caster, spell, target, sequence));
            Volatile.Write(ref this.caster, caster);
            Volatile.Write(ref watchUntil, Math.Max(watchUntil, now + Lifetime(spell)));
            if (AllianceSupportPolicy.IsRaise(spell)) Interlocked.Increment(ref raiseSubmitted);
            else if (spell == AllianceSupportPolicy.Esuna) Interlocked.Increment(ref cleanseSubmitted);
            else Interlocked.Increment(ref submitted);
        }
    }

    internal bool Receive(long now, uint caster, uint spell, uint target, uint sequence)
    {
        if (sequence == 0) return false;
        lock (pending)
        {
            ExpireLocked(now);
            if (sequence == lastSequence && now - lastReceipt <= 5000) return false;
            var match = -1;
            for (var i = 0; i < pending.Count; i++)
            {
                var request = pending[i];
                if (now < request.At || caster != request.Caster || spell != request.Spell || target != request.Target)
                    continue;
                if (request.Sequence == sequence) { match = i; break; }
                // The game assigns the sequence of a queued GCD only when the cast starts.
                if (request.Sequence == 0 && match < 0) match = i;
            }
            if (match < 0) return false;
            pending.RemoveAt(match);
            if (AllianceSupportPolicy.IsRaise(spell)) Interlocked.Increment(ref raiseConfirmed);
            else if (spell == AllianceSupportPolicy.Esuna) Interlocked.Increment(ref cleanseConfirmed);
            else
            {
                follow[target] = (caster, now + 15000);
                Interlocked.Increment(ref confirmed);
            }
            lastSequence = sequence;
            lastReceipt = now;
            return true;
        }
    }

    internal bool ContinueHealing(long now, uint source, uint recipient, bool injured)
    {
        lock (pending)
        {
            if (!follow.TryGetValue(recipient, out var last)) return false;
            if (injured && source == last.Caster && now <= last.Until) return true;
            follow.Remove(recipient);
            return false;
        }
    }

    internal void Expire(long now)
    {
        lock (pending)
        {
            ExpireLocked(now);
            foreach (var entry in follow)
                if (entry.Value.Until < now) follow.Remove(entry.Key);
        }
    }

    private void ExpireLocked(long now)
    {
        for (var i = pending.Count - 1; i >= 0; --i)
            if (now - pending[i].At > Lifetime(pending[i].Spell)) pending.RemoveAt(i);
        if (pending.Count == 0) Volatile.Write(ref caster, 0);
    }
}
