using War = LocalToolkit.PvpWarriorPolicy;

namespace LocalToolkit;

// Keep automatic request timing and yielding to other inputs separate.
// A local "handled" sequence can advance before the corresponding effect.
internal sealed class PvpWarriorTiming
{
    private long screamAt, sentAt, gcdUntil;
    private uint screamSequence, action, sequence;
    private uint lastUsed, external;
    private long externalAt;
    private uint lastReply;
    private long replyAt;
    private bool sampled;

    internal void Reset()
    {
        screamSequence = action = sequence = 0;
        screamAt = sentAt = gcdUntil = 0;
        sampled = false;
        lastUsed = external = 0;
        externalAt = 0;
        lastReply = 0;
        replyAt = 0;
    }

    // A queued dash can start after the manual input grace period has elapsed.
    // Follow only a new sequence observed in this session. Re-reading the same
    // unhandled value must never extend the wait.
    internal void ObserveSequence(long now, uint used, uint handled)
    {
        if (sampled && used != lastUsed)
        {
            external = used;
            externalAt = now;
        }
        sampled = true;
        lastUsed = used;
        if (external == handled || external == lastReply && now - replyAt is >= 0 and < 1200) external = 0;
    }

    internal void ObserveReply(uint seq, long now)
    {
        if (seq == 0) return;
        (lastReply, replyAt) = (seq, now);
        if (seq == external) external = 0;
    }

    internal bool YieldAttack(long now) => external != 0 && now - externalAt is >= 0 and < 1200;

    internal void Submit(long now, uint id, uint seq)
    {
        if (seq == 0) return;
        lastUsed = seq;
        external = 0;
        if (id == War.Scream)
        {
            screamAt = now;
            screamSequence = seq;
        }
        else if (War.Weaponskill(id) || id is War.Blota or War.Bloodwhetting or War.Orogeny or War.Wrath)
        {
            sentAt = now;
            action = id;
            sequence = seq;
        }
    }

    // Call only after the request ledger has attributed the reply to us.
    internal void Receive(PvpMatchStats.Reply e)
    {
        if (e.Action == War.Scream && screamSequence != 0 && e.At >= screamAt &&
            (e.Sequence == 0 || e.Sequence == screamSequence))
        {
            if (e.Error != 0 || e.ScreamTargets.HasValue) screamSequence = 0;
            return;
        }
        if (sequence == 0 || e.Action != action || e.At < sentAt ||
            (e.Sequence != sequence && !(e.Sequence == 0 && e.Error != 0))) return;
        if (e.Error == 0 && War.Weaponskill(action) && e.At - sentAt >= 800)
            gcdUntil = Math.Min(sentAt + 4150, e.At + 2250);
        sequence = 0;
    }

    // The LB raises maximum HP at acknowledgement, then heals in the later
    // source effect. Release as soon as that effect arrives, even with 0 targets.
    internal bool ScreamPending(long now) => screamSequence != 0 && now - screamAt is >= 0 and < 1750;
    internal bool Waiting(long now) => ScreamPending(now) || sequence != 0 &&
        now >= sentAt && now - sentAt < (War.Weaponskill(action) ? 1900 : 1000);
    internal bool HoldGcd(long now, uint id) => War.Weaponskill(id) && now < gcdUntil;
    internal bool DeferHeal(long now, uint hp, uint max, bool burst) =>
        Waiting(now) && !burst && hp > 0 && hp <= max && !PvpAbilityPolicy.Low(hp, max, 50);
}
