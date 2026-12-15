using LocalToolkit;
using War = LocalToolkit.PvpWarriorPolicy;

internal static class WarriorTimingTests
{
    internal static void Run(Action<bool, string> check)
    {
        const long start = 10000;
        var clock = new PvpWarriorTiming();
        clock.ObserveSequence(start, 40, 39);
        check(!clock.YieldAttack(start), "WAR initial sample ignores a stale request");
        clock.ObserveSequence(start + 50, 41, 40);
        clock.ObserveReply(40, start + 80);
        clock.ObserveReply(0, start + 90);
        check(clock.YieldAttack(start + 100) && !clock.Waiting(start + 100) &&
            !clock.DeferHeal(start + 100, 70, 100, false), "WAR new external input holds attacks only");
        clock.ObserveSequence(start + 1200, 41, 40);
        check(clock.YieldAttack(start + 1249) && !clock.YieldAttack(start + 1250),
            "WAR repeated stale sequence cannot extend the external pause");
        clock.ObserveSequence(start + 1300, 42, 41);
        clock.ObserveSequence(start + 1350, 43, 41);
        clock.ObserveReply(42, start + 1390);
        check(clock.YieldAttack(start + 1400), "WAR prior reply cannot release newer input");
        clock.ObserveReply(43, start + 1450);
        check(!clock.YieldAttack(start + 1450), "WAR matching reply releases immediately");
        clock.ObserveReply(44, start + 1510);
        clock.ObserveSequence(start + 1550, 44, 43);
        check(!clock.YieldAttack(start + 1550), "WAR reply before first sample of request prevents a false pause");
        clock.ObserveSequence(start + 1600, 45, 44);
        clock.ObserveSequence(start + 1650, 45, 45);
        check(!clock.YieldAttack(start + 1650), "WAR local handled sequence releases without a reply");
        clock.Submit(start + 1700, War.HeavySwing, 46);
        clock.ObserveSequence(start + 1710, 46, 45);
        check(!clock.YieldAttack(start + 1710) && clock.Waiting(start + 1710), "WAR own request never retriggers external pause");
        clock.ObserveSequence(start + 1800, 47, 46);
        clock.Reset();
        check(!clock.YieldAttack(start + 1810) && !clock.Waiting(start + 1810), "WAR reset clears both holds");
        // Numbered acknowledgement and later source/target effects in four
        // CN Red Sands requests across two matches. Nothing here casts actions.
        foreach (var (ack, effect, affected) in new[] { (109, 1295, 1), (337, 1535, 2), (137, 1280, 1), (131, 1271, 1) })
        {
            var stats = new PvpMatchStats();
            clock.Reset();
            stats.Submit(start, War.Scream, 42, true);
            clock.Submit(start, War.Scream, 42);
            void Deliver(PvpMatchStats.Reply e) { if (stats.Receive(e)) clock.Receive(e); }
            Deliver(new(start + ack, War.Scream, 42));
            Deliver(new(start + 350, War.Scream, 0));
            check(clock.ScreamPending(start + effect - 1), "WAR do not treat numbered Scream reply as the heal");
            check(clock.DeferHeal(start + 400, 61320, 82500, false) &&
                !clock.DeferHeal(start + 400, 61320, 82500, true) &&
                !clock.DeferHeal(start + 400, 41250, 82500, false), "WAR hold routine heal, keep burst or emergency healing");
            Deliver(new(start + effect, War.Scream, 0, ScreamTargets: affected));
            check(!clock.Waiting(start + effect) && !clock.DeferHeal(start + effect, 61320, 82500, false) &&
                stats.ScreamText.Contains($"禁防 {affected} 人次"), "WAR release on actual effect and count targets");
        }
        clock.Submit(start, War.Scream, 28);
        clock.Receive(new(start + 80, War.Scream, 29, 579));
        check(clock.Waiting(start + 1749) && !clock.Waiting(start + 1750), "WAR bounded timeout and unrelated rejection");
        clock.Receive(new(start + 90, War.Scream, 28, 579));
        check(!clock.Waiting(start + 100), "WAR release immediately on matched Scream rejection");
        clock.Submit(start, War.Cyclone, 4);
        clock.Receive(new(start + 400, War.Cyclone, 0));
        clock.Receive(new(start + 490, War.Cyclone, 5));
        check(clock.Waiting(start + 479) && clock.Waiting(start + 1152) && !clock.Waiting(start + 1900),
            "WAR await numbered Cyclone reply at observed early heal and Orogeny attempts");
        clock.Receive(new(start + 1745, War.Cyclone, 4));
        check(!clock.Waiting(start + 1746) && clock.HoldGcd(start + 2484, War.FellCleave) &&
            !clock.HoldGcd(start + 2484, War.Orogeny) && !clock.HoldGcd(start + 2484, War.Wrath) &&
            !clock.HoldGcd(start + 2484, PvpAbilityPolicy.Recuperate) && !clock.HoldGcd(start + 4111, War.FellCleave),
            "WAR delay only the next weaponskill after a very late confirmation");
        clock.Reset();
        check(!clock.HoldGcd(start + 2484, War.FellCleave), "WAR old match cannot delay another match");
        clock.Submit(start, War.InnerChaos, 77);
        clock.Receive(new(start + 509, War.InnerChaos, 77));
        check(!clock.Waiting(start + 510) && !clock.HoldGcd(start + 2400, War.FellCleave), "WAR ordinary latency unchanged");
        clock.Submit(start, War.Ruination, 27);
        clock.Receive(new(start + 900, War.Ruination, 0, 579));
        check(!clock.Waiting(start + 930) && !clock.HoldGcd(start + 2400, War.HeavySwing),
            "WAR a correlated sequence-less rejection is not a cooldown");
        clock.Submit(start, War.Blota, 14);
        check(clock.Waiting(start + 483) && !clock.Waiting(start + 1000), "WAR keep short hold while pull reply is missing");
        clock.Reset();
        clock.Submit(start, War.Scream, 0);
        check(!clock.Waiting(start + 400), "do not claim an untracked LB");
        check(War.ExpiringChaos(.013f) && War.ExpiringChaos(.2f) && !War.ExpiringChaos(.21f) &&
            !War.ExpiringChaos(7.2f) && !War.ExpiringChaos(float.NaN), "WAR avoid stale Inner Chaos at 13ms remaining");
        War.Contact[] group = [new(1, new(0, 1), false), new(2, new(1, 3), false), new(3, new(-1, 0), true)];
        check(War.Coverage(1, new(0, 1), [], group) == 2 &&
            War.Coverage(3, new(-1, 0), [3054], group) == 2 &&
            War.Coverage(1, new(0, 1), [3021], group) == 1 &&
            War.Coverage(1, new(0, 1), [1303], group) == 1 &&
            War.Coverage(1, new(0, 1), [3054], group) == 3, "WAR prefer useful Scream coverage without double-counting primary");
    }
}
