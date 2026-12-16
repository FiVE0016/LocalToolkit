using LocalToolkit;

internal static class RadarAlertTests
{
    internal static void Run(Action<bool, string> check)
    {
        var radar = new PvpRadarAlert();
        const uint basic = 29402;
        check(!radar.Observe(0, 0, [1]), "disabled radar stays silent");
        check(!radar.Observe(100, basic, [0, 0xE0000000]), "ignore invalid contacts");
        check(radar.Observe(200, basic, [1, 1, 2]), "one sound for simultaneous arrivals");
        check(!radar.Observe(300, basic, [2, 1]), "no alert on repeated sweep or reordering");
        check(!radar.Observe(2199, basic, [1, 2, 3]), "suppress later arrivals within 2 seconds");
        check(!radar.Observe(2200, basic, [1, 2, 3]), "cooldown has no trailing sound");
        check(radar.Observe(2300, basic, [1, 2, 3, 4]), "new arrival while others remain");
        check(!radar.Observe(9300, basic, [1, 2, 3, 4]), "frame stall cannot rearm continuous contacts");
        check(!radar.Observe(9400, basic, [1]), "no sound on departure");
        check(!radar.Observe(10199, basic, [1, 2]), "brief edge jitter is silent");
        check(radar.Observe(10200, basic, [1, 2, 3]), "800 ms observed absence rearms a contact");
        check(!radar.Observe(11000, basic, []), "empty sweep has no sound");
        check(!radar.Observe(11800, basic, []), "expired entries are discarded silently");
        check(radar.Observe(12200, basic, [1]), "arrival exactly at cooldown boundary");
        check(!radar.Observe(12300, 0, [1]) && radar.Observe(12400, basic, [1]),
            "disabling clears contacts and cooldown");
        check(radar.Observe(12500, 29058, [1]), "new job uses a fresh contact snapshot");
        radar.Reset();
        check(radar.Observe(12600, basic, [1]), "zone or death reset clears cooldown");
    }
}
