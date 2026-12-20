using LocalToolkit;
using static LocalToolkit.PvpGuardWatch.Overlap;
using static LocalToolkit.PvpTargetPolicy;

internal static class GuardWatchTests
{
    private const uint Enemy = 41, Job = 31;

    internal static void Run(Action<bool, string> check)
    {
        check(PvpGuardWatch.IsGuard(29054) && PvpGuardWatch.IsGuard(29735) &&
            !PvpGuardWatch.IsGuard(3054) && !PvpGuardWatch.IsGuard(3673),
            "Guard action IDs are separate from status IDs");
        Bridge(check);
        Cooldown(check);
        Attribution(check);
        Ranking(check);
    }

    private static void Bridge(Action<bool, string> check)
    {
        var watch = new PvpGuardWatch();
        watch.Used(0, 10000, 1);
        watch.Used(0xE0000000, 10000, 1);
        watch.Used(Enemy, 0, 1);
        check(!watch.Pending(0, 10000) && !watch.Pending(0xE0000000, 10000) &&
            !watch.Pending(Enemy, 100), "Invalid entities and timestamps do not arm Guard");
        watch.Used(Enemy, 10000, 2);
        watch.Observe(Enemy, Job, 10010, false);
        check(!watch.Pending(Enemy, 9999) && watch.Pending(Enemy, 10010) &&
            !watch.Pending(Enemy + 1, 10010), "Bridge is per enemy and starts at the action");
        check(watch.AtHit(Enemy, 9900, 10020) == None && watch.Priority(Enemy, 10020, 800) == 0,
            "Action alone proves neither a guarded hit nor an opening");
        watch.Used(Enemy, 10200, 2);
        watch.Prune(10600);
        check(watch.Pending(Enemy, 10600) && !watch.Pending(Enemy, 10601),
            "Pruning preserves all 600 ms without duplicate extension");
        watch.Prune(10601);
        watch.Observe(Enemy, Job, 10700, false);
        check(watch.Priority(Enemy, 10700, 800) == 0, "Unconfirmed action grants no cooldown preference");

        watch.Used(Enemy, 20000, 3);
        watch.Observe(Enemy, Job, 20050, true);
        check(watch.Priority(Enemy, 20050, 800) == 0, "Active Guard never grants an opening");
        watch.Observe(Enemy, Job, 20100, false);
        watch.Used(Enemy, 20110, 4);
        check(!watch.Pending(Enemy, 20110) && watch.Priority(Enemy, 20110, 800) == 2,
            "Visible cancellation ends the veto and a cancel action cannot restart it");
        watch.Observe(Enemy, Job, 20070, true);
        check(watch.Priority(Enemy, 20120, 800) == 2, "Out-of-order samples cannot resurrect Guard");
        watch.Observe(Enemy, Job + 1, 20130, false);
        check(watch.Priority(Enemy, 20130, 800) == 0, "Job change discards previous cooldown");
    }

    private static void Cooldown(Action<bool, string> check)
    {
        var watch = new PvpGuardWatch();
        watch.Used(Enemy, 10000, 11);
        watch.Observe(Enemy, Job, 10100, true);
        watch.Observe(Enemy, Job, 11000, false);
        watch.Used(Enemy, 18500, 11);
        watch.Observe(Enemy, Job, 19000, false);
        check(!watch.Pending(Enemy, 19000) && watch.Priority(Enemy, 19000, 800) == 2 &&
            watch.Priority(Enemy, 19001, 800) == 1, "Fresh opening decays after eight seconds; replay ignored");
        watch.Observe(Enemy, Job, 38000, false);
        check(watch.Priority(Enemy, 38000, 1499) == 1 && watch.Priority(Enemy, 38000, 1500) == -1,
            "Compare landing time to Guard recast from use, with half-second safety margin");
        watch.Observe(Enemy, Job, 39500, false);
        check(watch.Priority(Enemy, 39500, 500) == 0, "Expired estimate is neutral");
        watch.Used(Enemy, 40000, 12);
        check(watch.Pending(Enemy, 40000), "New Guard after cooldown arms a fresh bridge");

        var observed = new PvpGuardWatch();
        observed.Observe(Enemy, Job, 9900, false);
        observed.Observe(Enemy, Job, 10000, true);
        observed.Observe(Enemy, Job, 11000, false);
        observed.Observe(Enemy, Job, 38000, false);
        check(observed.Priority(Enemy, 38000, 1399) == 1 && observed.Priority(Enemy, 38000, 1400) == -1,
            "A recent clear sample bounds onset when the action was missed");
        var partial = new PvpGuardWatch();
        partial.Observe(Enemy, Job, 10000, true);
        partial.Observe(Enemy, Job, 11000, false);
        partial.Observe(Enemy, Job, 34000, false);
        check(partial.Priority(Enemy, 34000, 1499) == 1 && partial.Priority(Enemy, 34000, 1500) == -1,
            "First sighting mid-Guard reserves up to four seconds already spent");
        partial.Prune(34450);
        check(partial.Priority(Enemy, 34450, 500) == 1 && partial.Priority(Enemy, 34451, 500) == 0,
            "A stale enemy loses cooldown preference");
        partial.Prune(34451);
        partial.Observe(Enemy, Job, 34460, false);
        check(partial.Priority(Enemy, 34460, 500) == 0, "Pruned IDs cannot inherit an earlier observation");
    }

    private static void Attribution(Action<bool, string> check)
    {
        var watch = new PvpGuardWatch();
        watch.Observe(Enemy, Job, 10000, true);
        check(watch.AtHit(Enemy, 10100, 10200) == Before, "Guard visible before submit");
        check(watch.AtHit(Enemy, 9900, 10200) == Uncertain && watch.AtHit(Enemy, 10000, 10200) == Uncertain,
            "Unknown start and same-tick ordering stay uncertain");
        check(watch.AtHit(Enemy, 9800, 9999) == None && watch.AtHit(Enemy, 10200, 10100) == None &&
            watch.AtHit(Enemy, 10100, 10351) == None, "No retroactive, reversed or stale Guard attribution");
        watch.Observe(Enemy, Job, 10250, false);
        check(watch.AtHit(Enemy, 10100, 10250) == None && watch.AtHit(Enemy, 10100, 10200) == Uncertain,
            "Guard ending by hit or between samples is not a confirmed overlap");
        watch.Observe(Enemy, Job, 20000, false);
        watch.Observe(Enemy, Job, 20100, true);
        check(watch.AtHit(Enemy, 19900, 20200) == After, "Clear after request proves later Guard onset");
        var packet = new PvpGuardWatch();
        packet.Used(Enemy, 30000, 1);
        packet.Observe(Enemy, Job, 30150, true);
        packet.Observe(Enemy, Job, 30200, false);
        check(packet.AtHit(Enemy, 29900, 30050) == After && packet.AtHit(Enemy, 30010, 30050) == Before,
            "Confirmed onset and effect timestamp survive delayed processing");
    }

    private static void Ranking(Action<bool, string> check)
    {
        var open = new Rank(19999, false, 12, 1, GuardWindow: 2);
        var normal = new Rank(10000, false, 5, 2, Window: 2);
        void Wins(Rank winner, Rank loser, string label, bool prefer = false) =>
            check(winner.BetterThan(loser, prefer) && !loser.BetterThan(winner, prefer), label);
        Wins(open, normal, "Guard opening precedes tactical window in same HP band");
        Wins(open with { GuardWindow = 0 }, normal with { GuardWindow = -1 },
            "Unknown cooldown beats a likely recast before impact");
        Wins(normal, open with { GuardWindow = 0 }, "Equal Guard windows preserve ordinary ranking");
        Wins(normal with { Hp = 9999 }, open with { Hp = 10000 }, "Guard preference cannot cross HP bands");
        Wins(normal with { Coverage = 1 }, open, "Coverage precedes Guard opening");
        Wins(normal with { Focus = 1 }, open, "Focus precedes Guard opening");
        Wins(normal with { Lethal = true }, open, "Lethal hit precedes Guard opening");
        Wins(normal with { Current = true }, open, "Explicit target preference remains first", true);
    }
}
