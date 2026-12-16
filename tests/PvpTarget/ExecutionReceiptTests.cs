using LocalToolkit;

internal static class ExecutionReceiptTests
{
    internal static void Run(Action<bool, string> check)
    {
        const uint action = 29405;
        var stats = new PvpMatchStats();
        var execution = stats.Execution;
        using (stats.TrackExecution(100, action)) { }
        check(execution.Attempts == 0, "execution probe is not a submission");

        using (stats.TrackExecution(200, action)) stats.Submit(200, action, 0, false);
        check(execution is { Attempts: 1, LocalRejects: 1, Unknown: 0 }, "local reject counts once");
        using (stats.TrackExecution(600, action)) stats.Submit(600, action, 11, true);
        stats.Submit(900, action, 12, true);
        check(!stats.Receive(new(920, action, 13)) && !stats.Receive(new(930, 29407, 11)),
            "foreign and mismatched replies ignored");
        check(!stats.Receive(new(940, action, 0, Error: 579)) && execution.ServerRejects == 0,
            "ambiguous rejection ignored");
        check(stats.Receive(new(950, action, 12, Hits: 1, Damage: 5000)) &&
            execution is { Attempts: 2, Unknown: 1, Confirmed: 0 }, "ordinary use of same action excluded");
        check(stats.Receive(new(1000, action, 11)) && execution.Confirmed == 1 && execution.Unknown == 0,
            "execution acknowledgment without damage");
        check(stats.Receive(new(1100, action, 0, Hits: 2, Damage: 7000)) && !stats.Receive(new(1110, action, 11)) &&
            execution is { Confirmed: 1, Hits: 0, Damage: 0 }, "duplicate and delayed hit never double counted");
        check(stats.Rows[action] is { Attempts: 3, Confirmed: 2, Hits: 3, Damage: 12000 },
            "original totals unchanged");

        using (stats.TrackExecution(1500, action)) stats.Submit(1500, action, 14, true);
        check(stats.Receive(new(1600, action, 0, Error: 579)) && execution.ServerRejects == 1 &&
            execution.Unknown == 0, "unique server rejection counted");
        check(!stats.Waiting(2110, 0), "tagged response still releases request wait");
        using (stats.TrackExecution(2200, action)) stats.Submit(2200, action, 0, true);
        check(!stats.Receive(new(2400, action, 0, Hits: 1, Damage: 1000)) && execution.Unknown == 1,
            "unnumbered effects cannot confirm an execution");
        using (stats.TrackExecution(3000, action)) stats.Submit(3000, action, 15, true);
        check(!stats.Receive(new(8001, action, 15)) && execution is { Attempts: 5, Confirmed: 1, Unknown: 2 },
            "expired receipt remains unconfirmed");
        check(new PvpMatchStats().Execution.Attempts == 0, "new match starts empty");
    }
}
