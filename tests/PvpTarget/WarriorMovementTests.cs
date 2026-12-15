using static LocalToolkit.PvpWarriorMovement;
using War = LocalToolkit.PvpWarriorPolicy;

internal static class WarriorMovementTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(Leaving(2.1f, .1f, 100) && Leaving(3.2f, .6f, 100),
            "WAR rapidly separating before the two observed range rejections");
        check(!Leaving(3.2f, 3, 100) && !Leaving(4.9f, 4.1f, 100) && !Leaving(2.1f, .1f, 200) &&
            !Leaving(1.4f, 0, 100) && !Leaving(4, 4, 100) && !Leaving(4, 5, 100),
            "WAR keep slower, close, stationary or approaching melee targets");
        foreach (var action in new[] { War.Orogeny, War.Cyclone })
        {
            check(RiskyCircle(action, 5.9f, 5.3f, 100) && RiskyCircle(action, 5.7f, 4.9f, 100) &&
                RiskyCircle(action, 5.9f, 5.8f, 100), $"WAR target leaving 6y circle {action}");
            check(!RiskyCircle(action, 5.9f, 6.1f, 100) && !RiskyCircle(action, 6, 6, 100) &&
                !RiskyCircle(action, 6, 5.99f, 100) && !RiskyCircle(action, 5.6f, 5.5f, 100) &&
                !RiskyCircle(action, 4.8f, 3.8f, 100), $"WAR keep stable or interior circle targets {action}");
        }
        foreach (var action in new uint[] { War.Wrath, War.Rampage, War.Bloodwhetting, War.FellCleave, 0 })
            check(!RiskyCircle(action, 5.9f, 5.3f, 100), $"WAR no movement filter on other skills {action}");
        foreach (var gap in new long[] { -1, 0, 59, 201, long.MaxValue })
            check(!Leaving(3.2f, .6f, gap) && !RiskyCircle(War.Cyclone, 5.9f, 5.3f, gap),
                $"WAR ignore invalid or stale samples {gap}");
        foreach (var invalid in new[] { -1, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            check(!Leaving(invalid, 1, 100) && !Leaving(3, invalid, 100) &&
                !RiskyCircle(War.Orogeny, invalid, 5, 100) && !RiskyCircle(War.Orogeny, 5.9f, invalid, 100),
                $"WAR invalid movement distance {invalid}");
        check(!Leaving(5, .1f, 100) && !RiskyCircle(War.Cyclone, 5.9f, 0, 100),
            "WAR ignore discontinuous position jumps");
    }
}
