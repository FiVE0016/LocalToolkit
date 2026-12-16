using LocalToolkit;

internal static class CadenceTests
{
    internal static void Run(Action<bool, string> check)
    {
        const long t = 10000;
        var clock = new PvpCadence();
        check(PvpCadence.Interval(false, false, true, false) == 90, "legacy cadence unchanged outside combat");
        check(PvpCadence.Interval(true, false, true, false) == 500, "reduce idle load outside PvP");
        check(PvpCadence.Interval(true, true, false, false) == 1000, "sleep when idle");
        check(PvpCadence.Interval(true, true, false, true) == 90, "focus tracker without rotation");
        check(PvpCadence.Interval(true, true, true, false) == 90 && !clock.Due(t), "normal target polling");
        check(clock.WatchBusy(t, .55f, 0) == 135 && !clock.Due(t + 134), "long lock has no fast probe");
        check(clock.WatchBusy(t, .05f, .3f) == 135 && !clock.Due(t + 134), "longer cast takes priority");
        check(clock.WatchBusy(t, .09f, .12f) == 90 && !clock.Due(t + 89), "busy beyond normal poll");
        check(clock.WatchBusy(t, .05f, .03f) == 90 && !clock.Due(t + 33) &&
            clock.Due(t + 34) && !clock.WaitGcd, "short lock predicts the later boundary");
        check(!clock.Released(.001f, false, false, false, 0), "never cast while animation lock positive");
        check(!clock.Released(0, true, false, false, 0), "casting remains authoritative");
        check(!clock.Released(0, false, true, false, 0), "yield to queued manual skill");
        check(!clock.Released(0, false, false, true, 0), "yield to manual ground targeting");
        check(clock.Released(0, false, false, false, 1.7f), "an ability can be checked between GCDs");
        clock.Reset();
        check(!clock.Due(t + 2500), "one observation only, no continuous full scans");
        check(clock.WatchBusy(t, 0, .04f) == 90 && clock.Due(t + 24), "short cast wake");
        clock.Reset();
        clock.WatchGcd(t, 0);
        clock.WatchGcd(t, .12f);
        clock.WatchGcd(t, float.NaN);
        check(!clock.Due(t + 89), "no repeated scans at ready or far GCD");
        clock.WatchGcd(t, .02f);
        check(!clock.Due(t + 3) && clock.Due(t + 4) && clock.WaitGcd, "short GCD wake");
        check(!clock.Released(0, false, false, false, .001f), "do not anticipate GCD");
        check(!clock.Released(float.NaN, false, false, false, 0) &&
            !clock.Released(0, false, false, false, float.NaN), "ignore invalid wake timers");
        check(clock.Released(0, false, false, false, 0), "post-GCD poll");
        clock.Reset();
        check(clock.WatchBusy(t, .001f, 0) == 90 && !clock.Due(t) && clock.Due(t + 1),
            "no repeated checks inside one tick");
        clock.Reset();
        check(clock.WatchBusy(t, float.PositiveInfinity, 0) == 90 && !clock.Due(t + 89),
            "invalid lock duration keeps normal cadence");

        var ledger = new PvpMatchStats();
        const uint action = 29405;
        ledger.Submit(t, action, 11, true);
        check(ledger.Waiting(t + 100, 11), "client handled sequence alone does not authorize immediate retry");
        check(ledger.Receive(new(t + 120, action, 11)) && ledger.Waiting(t + 199, 11) &&
            !ledger.Waiting(t + 200, 11), "early reply still respects the existing submission delay");
        ledger.Submit(t + 500, action, 12, true);
        check(ledger.Waiting(t + 1000, 11), "a cleared lock cannot bypass a missing reply");
    }
}
