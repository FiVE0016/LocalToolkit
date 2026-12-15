namespace LocalToolkit;

// One short history per visible player. Track actual HP changes, not changes
// in mitigation, shield expiry or how often the same target was queried.
internal sealed class PvpFinisherPolicy
{
    internal const int ImpactMs = 1500;
    private readonly Queue<(long At, long Delta)> changes = new(8);
    private uint hp, max;
    internal long LastSample { get; private set; }

    internal void Sample(long now, uint current, uint maximum)
    {
        if (current == 0 || current > maximum || maximum != max || hp == 0 ||
            now < LastSample || now - LastSample > 500)
            changes.Clear();
        else if (current != hp)
            changes.Enqueue((now, (long)current - hp));
        while (changes.TryPeek(out var first) && now - first.At > ImpactMs) changes.Dequeue();
        hp = current <= maximum ? current : 0;
        max = maximum;
        LastSample = now;
    }

    internal bool CanFinish(long now, int shieldPercent, double effectiveHp, int allies)
    {
        // Never rely on future damage to reach the initial 40,000 threshold.
        if (hp == 0 || !PvpMachinistPolicy.CanFinish(effectiveHp)) return false;
        var raw = hp + max * (Math.Max(0, shieldPercent) / 100.0);
        var regen = max * .02;
        double healing = 0, damage = 0;
        long oldest = 0, newest = long.MaxValue;
        foreach (var (at, delta) in changes)
        {
            var age = now - at;
            if (age < 0 || age > ImpactMs) continue;
            if (delta > 0)
            {
                // A recent natural tick is unlikely to repeat before impact.
                if (Math.Abs(delta - max * .02) < 1) regen = 0;
                else if (delta > max * .02) healing += delta * (1 - age / (double)ImpactMs);
            }
            else if (allies > 0 && -delta >= max * .02)
            {
                oldest = Math.Max(oldest, age);
                newest = Math.Min(newest, age);
                damage -= delta;
            }
        }

        // One possible natural tick and at most one Recuperate. The measured
        // losses already include allied hits, so never multiply by vote count.
        var recovery = Math.Min(max - hp, regen + Math.Min(16000, healing));
        double incoming = 0;
        if (newest <= ImpactMs / 2 && oldest - newest >= 250)
        {
            // Require distinct waves, not a single hit or simultaneous packets.
            // Use the interval between hits (at least 600 ms for the estimate)
            // so another poll alone cannot immediately reverse the decision.
            incoming = damage * ImpactMs / Math.Max(600, oldest - newest);
        }
        // Check both ends independently. Do not count on allies to offset a
        // heal, or on a possible heal to save a target already dying to focus.
        return incoming < raw && PvpMachinistPolicy.CanFinish((raw + recovery) * (effectiveHp / raw));
    }
}
