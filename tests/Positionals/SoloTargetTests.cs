using LocalToolkit;

internal static class SoloTargetTests
{
    internal static void Run(Action<bool, string> check)
    {
        const ulong enemy = 0x40000001, other = 0x40000002, friend = 0x10000001;
        var policy = new MeleeSoloTarget();

        void Poll(long now, ulong current, ulong candidate, ulong expected, string label, bool paused = false,
            bool includeCleared = false) =>
            check(policy.Poll(current, candidate, paused, now, includeCleared: includeCleared) == expected, "solo target: " + label);

        Poll(0, 0, enemy, 0, "initial sample");
        Poll(149, 0, enemy, 0, "not settled");
        Poll(150, 0, enemy, enemy, "virtual ID after settling");
        Poll(151, 0, enemy, enemy, "keep supplying the virtual ID on the next frame");
        Poll(400, 0, enemy, enemy, "continue without writing a target");
        Poll(600, enemy, enemy, 0, "hard target takes priority");
        policy.ManualClear(enemy);
        Poll(800, 0, enemy, 0, "player cleared selection");
        Poll(1000, 0, 0, 0, "second enemy or missing list");
        Poll(1100, 0, enemy, 0, "original enemy unique again");
        Poll(1600, 0, enemy, 0, "still respect clear");
        Poll(1800, 0, other, 0, "new enemy waits");
        Poll(1950, 0, other, other, "new enemy permitted");
        Poll(2100, 0, enemy, 0, "do not cycle back");
        Poll(2400, 0, enemy, 0, "old enemy stays released");
        check(policy.IsCleared(enemy), "manual clear remains distinct from target loss");
        policy.ManualSelect(enemy);
        check(!policy.IsCleared(enemy), "reselect cancels the manual release");
        Poll(2450, enemy, 0, 0, "selected again");
        Poll(2470, 0, enemy, 0, "subsequent automatic loss settles again");
        Poll(2620, 0, enemy, enemy, "no permanent block after re-selection");

        policy.Reset();
        Poll(0, 0, enemy, 0, "new fight");
        Poll(100, friend, enemy, 0, "friend interrupts pending selection");
        Poll(400, friend, enemy, 0, "never replace a friend");
        Poll(410, other, enemy, 0, "never replace a different enemy");
        Poll(650, other, enemy, 0, "respect manual enemy");
        Poll(700, 0, enemy, 0, "wait again after previous target disappears");
        Poll(850, 0, enemy, enemy, "may use a fresh enemy virtually");
        Poll(900, 0, other, 0, "previously selected enemy returns");
        Poll(1100, 0, other, other, "earlier selection alone does not suppress the enemy");

        policy.Reset();
        Poll(0, enemy, 0, 0, "boss selected at pull");
        Poll(50, 0, 0, 0, "temporary loss on phase change");
        Poll(1200, 0, 0, 0, "boss unavailable");
        Poll(1600, 0, enemy, 0, "same boss returns");
        Poll(1749, 0, enemy, 0, "wait for stable return");
        Poll(1750, 0, enemy, enemy, "resume without requiring a manual reselect");
        Poll(1800, enemy, 0, 0, "temporary hard target");
        Poll(1850, 0, enemy, 0, "automation clears while the boss is still attackable");
        Poll(2000, 0, enemy, enemy, "same boss eligible after automatic loss");
        Poll(2200, enemy, 0, 0, "cancel key fallback");
        check(policy.Poll(0, enemy, true, 2250, cancelPressed: true) == 0, "cancel key without priority tracking");
        Poll(2500, 0, enemy, 0, "respect fallback cancellation");
        policy.Reset();
        check(!policy.IsCleared(enemy), "combat exit resets manual cancellation");
        Poll(0, enemy, 0, 0, "borrowed hard target", true);
        Poll(400, 0, enemy, 0, "borrow ended");
        Poll(550, 0, enemy, enemy, "borrowing does not suppress following");

        policy.Reset();
        Poll(0, enemy, 0, 0, "manual target while paused and list missing", true);
        policy.ManualClear(0);
        Poll(20, 0, enemy, 0, "cleared during pause", true);
        Poll(400, 0, enemy, 0, "manual clear respected");
        Poll(800, 0, enemy, 0, "manual clear persists");

        foreach (var cancelKey in new[] { false, true })
        {
            policy.Reset();
            Poll(0, enemy, 0, 0, "selected before clear");
            if (!cancelKey) policy.ManualClear(enemy);
            check(policy.Poll(0, enemy, true, 10, cancelPressed: cancelKey, includeCleared: true) == 0,
                "pause on clear even when following cleared targets");
            Poll(20, 0, enemy, 0, "cleared enemy starts settling", includeCleared: true);
            Poll(169, 0, enemy, 0, "cleared enemy still settling", includeCleared: true);
            Poll(170, 0, enemy, enemy, "resume virtual following after clear", includeCleared: true);
            Poll(171, 0, enemy, 0, "disabling immediately respects the original clear");
            Poll(350, 0, enemy, 0, "clear still applies after the settle delay");
            check(policy.IsCleared(enemy), "following never consumes the clear");
        }

        policy.Reset();
        policy.ManualClear(enemy);
        Poll(400, 0, enemy, 0, "enable after manual clear", includeCleared: true);
        Poll(550, 0, enemy, enemy, "cleared enemy stable again", includeCleared: true);
        Poll(560, friend, enemy, 0, "friend still takes priority", includeCleared: true);
        Poll(580, other, enemy, 0, "manual target changed", includeCleared: true);
        Poll(750, other, enemy, 0, "other selected enemy still takes priority", includeCleared: true);
        Poll(800, 0, enemy, 0, "settle after selection", includeCleared: true);
        Poll(950, 0, enemy, 0, "pause still interrupts", paused: true, includeCleared: true);
        Poll(960, 0, enemy, 0, "settle after pause", includeCleared: true);
        Poll(1110, 0, enemy, enemy, "resume after pause", includeCleared: true);
        Poll(1120, 0, 0, 0, "multiple enemies still interrupt", includeCleared: true);
        Poll(1130, 0, enemy, 0, "settle after multiple enemies", includeCleared: true);

        policy.Reset();
        Poll(0, 0, enemy, 0, "settling");
        Poll(100, 0, 0, 0, "multiple enemies cancel pending");
        Poll(150, 0, enemy, 0, "settling starts again");
        Poll(275, 0, other, 0, "changed candidate restarts delay");
        Poll(420, 0, other, 0, "changed candidate still settling");
        Poll(425, 0, other, 0, "pause interrupts delay", true);
        Poll(800, 0, other, 0, "resume starts fresh");
        Poll(950, 0, other, other, "stable after pause");
        Poll(980, 0, other, other, "remains stable");
        Poll(1000, 0, 0, 0, "stop immediately on multiple enemies");
        Poll(1100, 0, other, 0, "previous virtual target must settle");
        Poll(1250, 0, other, other, "same virtual ID is reusable");
        Poll(1260, 0, other, 0, "interrupt a stable target", true);
        Poll(1300, 0, other, 0, "after manual interrupt wait again");
        Poll(1450, 0, other, other, "resume after interruption");
        Poll(1500, 0, enemy, 0, "virtual target change");
        Poll(1650, 0, enemy, enemy, "second virtual target stable");
        Poll(1700, 0, other, 0, "switch back after another candidate");
        Poll(1850, 0, other, other, "no suppression of previous virtual ID");

        policy.Reset();
        Poll(50, 0, 0xE0000000, 0, "default candidate");
        Poll(400, 0, 0xE0000000, 0, "never request a default ID");
        Poll(500, 0, ulong.MaxValue, 0, "blocked sentinel");
        Poll(850, 0, ulong.MaxValue, 0, "never request a blocked sentinel");
        Poll(900, 0xE0000000, enemy, 0, "empty target sentinel");
        Poll(1000, 0, enemy, 0, "wait");
        Poll(950, 0, enemy, 0, "clock moved backwards");
        Poll(1050, 0, enemy, 0, "restart on clock regression");
        Poll(3000, 0, enemy, 0, "stale sample after a long gap");
        Poll(3150, 0, enemy, enemy, "same ID allowed after combat reset");

        policy.Reset();
        Poll(0, 0, enemy, 0, "pending before zoning");
        policy.Reset();
        Poll(200, 0, enemy, 0, "no carry-over across zones");
        Poll(350, 0, enemy, enemy, "new zone settles");
    }
}
