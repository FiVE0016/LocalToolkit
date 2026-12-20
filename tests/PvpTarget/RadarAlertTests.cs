using LocalToolkit;
using static LocalToolkit.RadarCue;

internal static class RadarAlertTests
{
    internal static void Run(Action<bool, string> check)
    {
        var radar = new PvpRadarAlert();
        void Expect(long now, ReadOnlySpan<uint> ids, RadarCue expected, string scenario,
            RadarCue enabled = All, bool independent = false, uint job = 31)
        {
            var actual = radar.Observe(now, job, ids, enabled, independent);
            check(actual == expected, $"radar {scenario} at {now} ms ({enabled}, independent={independent}): expected {expected}, got {actual}");
        }

        Expect(0, [1], None, "unknown job", job: 0);
        Expect(100, [0, 0xE0000000], None, "invalid contacts do not start occupancy");
        Expect(200, [1, 1, 2, 0], Enter, "simultaneous arrivals merge");
        Expect(300, [2, 1, 0xE0000000, 2], None, "duplicates and reordering are not movement");
        Expect(350, [3, 2, 1], None, "first second suppresses extra arrivals in priority mode");
        Expect(400, [1], None, "partial departures never interrupt the occupied interval");
        Expect(450, [1, 2], None, "rapid re-entry before the first tick is silent");
        Expect(1199, [2, 1], None, "less than one second of occupancy");
        Expect(1200, [1, 2], Stay, "individual changes never postpone the first tick");
        Expect(1201, [1, 2], None, "one sound per occupied second");
        Expect(2200, [1, 2], Stay, "repeat while occupied");
        Expect(3200, [], Exit, "last enemy leaves on a tick, no stay");
        Expect(4200, [], None, "empty circle stops the clock");
        Expect(4300, [2], Enter, "first contact starts a new period");
        Expect(5299, [2], None, "empty time never contributes to the next period");
        Expect(5300, [2], Stay, "first tick of the new period");
        Expect(5301, [0, 0xE0000000], Exit, "invalid-only sample counts as empty");

        // Replacing every ID in one sweep fires both transitions without emptying
        // the circle. Check every nonempty event mask in both playback modes.
        foreach (var independent in new[] { false, true })
        foreach (var mask in new[] { Enter, Exit, Stay, Enter | Exit, Stay | Enter, Stay | Exit, All })
        {
            radar.Reset();
            Expect(100, [1, 2, 3], mask & Enter, "arrival only", mask, independent);
            var highest = (mask & Stay) != 0 ? Stay : (mask & Enter) != 0 ? Enter : Exit;
            Expect(1100, [4, 5, 5], independent ? mask : highest,
                "all three events coincide, disabled choices cannot preempt enabled ones", mask, independent);
            Expect(1101, [5, 4], None, "suppressed events never replay", mask, independent);
            Expect(2100, [4, 5], mask & Stay, "turnover preserves occupancy cadence", mask, independent);
            var transitions = mask & (Enter | Exit);
            var occupiedPriority = !independent && (mask & Stay) != 0;
            var swap = independent ? transitions : occupiedPriority ? None : highest;
            Expect(2150, [3, 4, 6], swap, "turnover between ticks honors the active mode", mask, independent);
            Expect(2200, [3], occupiedPriority ? None : mask & Exit,
                "partial departure between ticks honors the active mode", mask, independent);
            Expect(2350, [3, 7], occupiedPriority ? None : mask & Enter,
                "later arrivals between ticks honor the active mode", mask, independent);
            Expect(3100, [3, 7], mask & Stay, "turnover does not move the next tick", mask, independent);
            Expect(3200, [], mask & Exit, "only the last departure ends the interval", mask, independent);
        }

        radar.Reset();
        Expect(0, [1], Enter, "first enemy enters");
        Expect(200, [1, 2], None, "other enemy enters before first tick");
        Expect(500, [2], None, "original enemy leaves before first tick");
        Expect(1000, [2], Stay, "one second occupied");
        Expect(1100, [2, 3], None, "entry right after a tick");
        Expect(1300, [3], None, "exit between ticks");
        Expect(1600, [4], None, "entire group replaced between ticks");
        Expect(1700, [4], None, "independent mode cannot replay suppressed changes", independent: true);
        Expect(1800, [5], Enter | Exit, "independent mode alerts for both changes", independent: true);
        Expect(1900, [6], None, "returning to priority immediately suppresses changes");
        Expect(2000, [6], Stay, "toggling never restarts the timer");
        Expect(2100, [7], Enter, "disabling stay immediately restores entry priority", Enter | Exit);
        Expect(2200, [7, 8], None, "enabling stay restores interval priority");
        Expect(2300, [], Exit, "last enemy leaves after switching modes");
        Expect(2400, [8], Enter, "a new interval has a genuine first entry");

        radar.Reset();
        Expect(0, [1], Enter, "zero timestamp is a valid start");
        Expect(1000, [1], Stay, "zero-based clock reaches its first tick");
        Expect(5400, [1], Stay, "a stalled frame emits one current tick, not several missed ones");
        Expect(5401, [1], None, "no catch-up on subsequent frames");
        Expect(6400, [1], Stay, "periodic playback continues after a stall");
        Expect(6500, [1], None, "disabling all events clears the snapshot", None);
        Expect(6600, [1], Enter, "re-enabling starts with fresh contacts");
        Expect(7400, [1], None, "no previous tick survives disable");
        Expect(7600, [1], Enter, "job change forgets pending occupancy", job: 19);
        Expect(7700, [1], None, "losing the current job is silent", job: 0);
        Expect(7800, [1], Enter, "returning from an unknown job starts fresh", job: 19);
        Expect(500, [1], Enter, "clock rollback drops the old snapshot", job: 19);
        Expect(1500, [1], Stay, "cadence restarts from the rolled-back time", job: 19);
        radar.Reset();
        Expect(1600, [1], Enter, "death or territory reset forgets the previous occupant", job: 19);
    }
}
