namespace LocalToolkit;

// Predict only when to re-read the client. The clock never grants permission
// to use an action or advances the request ledger.
internal sealed class PvpCadence
{
    internal const int NormalMs = 90;
    private long probeAt = long.MaxValue;
    internal bool WaitGcd { get; private set; }

    internal static int Interval(bool enabled, bool pvp, bool rotation, bool focus) =>
        !rotation && !focus ? 1000 : enabled && !pvp ? 500 : NormalMs;

    internal void Reset()
    {
        probeAt = long.MaxValue;
        WaitGcd = false;
    }

    internal bool Due(long now) => now >= probeAt;

    // Keep movement, HP and enemy history samples well within their tracking windows.
    // Re-read a short lock about one frame early to account for rounding and frame timing.
    internal int WatchBusy(long now, float animation, float cast)
    {
        var remaining = MathF.Max(animation, cast);
        if (!float.IsFinite(remaining) || remaining < 0) return NormalMs;
        if (remaining >= .2f) return 135;
        if (remaining <= .09f) Schedule(now, remaining, false);
        return NormalMs;
    }

    internal void WatchGcd(long now, float remaining)
    {
        if (remaining is > 0 and <= .09f) Schedule(now, remaining, true);
    }

    private void Schedule(long now, float remaining, bool gcd)
    {
        probeAt = now + Math.Max(1, (int)(remaining * 1000) - 16);
        WaitGcd = gcd;
    }

    internal bool Released(float animation, bool casting, bool queued, bool aiming, float gcd) =>
        float.IsFinite(animation) && animation <= 0 && !casting && !queued && !aiming &&
        (!WaitGcd || float.IsFinite(gcd) && gcd <= 0);
}
