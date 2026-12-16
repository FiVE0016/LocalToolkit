using LocalToolkit;
using Smn = LocalToolkit.PvpSummonerPolicy;
using static LocalToolkit.PvpAbilityPolicy;

internal static class MatchTests
{
    internal static void Run(Action<bool,string> check)
    {
        foreach (uint zone in new uint[] { 1032, 1116, 1117, 1357, 1358 })
            check(PvpRestWindow.Harmless(zone,14470,11350), $"do not count the tactical crystal in {zone}");
        foreach (var npc in new (uint Id, uint Name)[] { (8062,12317), (15775,12278), (15776,12279),
            (14470,108), (9020,11352), (14471,11351), (0,0), (1234,11350), (15774,12317) })
            check(!PvpRestWindow.Harmless(1116,npc.Id,npc.Name), $"keep potential threat {npc.Id}/{npc.Name}");
        check(PvpRestWindow.Harmless(1116,15774,6091) && PvpRestWindow.Harmless(1060,14472,11353)
            && PvpRestWindow.Harmless(250,8016,541), "specific reward markers and training dummy");
        check(!PvpRestWindow.Harmless(431,14470,11350) && !PvpRestWindow.Harmless(1116,14472,11353) &&
            !PvpRestWindow.Harmless(1034,15774,6091), "unknown territories do not inherit map exceptions");
        var sprint = new PvpSprintWindow();
        for (int ms = 0; ms < 800; ms += 100)
            check(!sprint.Ready(ms,true), "short line of sight failures don't trigger sprint");
        check(sprint.Ready(800,true), "sustained obstruction permits sprint");
        check(sprint.Ready(900,false) && !sprint.Ready(1000,true), "clear road is immediate and resets hysteresis");
        check(!sprint.Ready(2000,true) && !sprint.Ready(1000,true), "do not reuse stale observations");
        sprint.Reset();
        check(!sprint.Ready(1100,true), "manual input invalidates the wait");

        var diagnostics = new PvpMatchDiagnostics();
        var rotation = new PvpMatchDiagnostics
            { Reranks = 3, Rescued = 1, FailedInputs = 6, IconSeen = true, IconChanges = 8, FilteredIcons = 5, AlternateProbes = 2 };
        rotation.Recommend(100, 29402, 123456789);
        rotation.Recommend(200, 29405, 123456789);
        rotation.Recommend(300, 29405, 987654321);
        rotation.Recommend(900, 29402, 123456789);
        check(rotation.Switches == 1 && rotation.Retargets == 1 && rotation.Recommendations == 4,
            "recommendation changes exclude long polling gaps");
        foreach (var reason in Enum.GetValues<RotationCheck>()) rotation.Wait(reason);
        rotation.Wait(PvpMatchDiagnostics.Selection(562, false), 562);
        check(rotation.Count(RotationCheck.Obstructed) == 2 && rotation.RotationText().Contains("562×1") &&
            !rotation.RotationText().Contains("123456789") && !rotation.RotationText().Contains("987654321") &&
            rotation.RotationText().Contains("图标变化 8，过滤 5"),
            "rotation checks identify causes without actor IDs");
        rotation.PvePresets = 2;
        rotation.PveAdjustments = 3;
        rotation.PveInputs = 4;
        rotation.PveRecovered = 5;
        rotation.InvalidPlans = 6;
        check(rotation.RotationText().Contains("PvE 推荐 2、变换 3、拦截外部输入 4、选技恢复 5、拦截无效自动方案 6"),
            "recommendations, corrections, requests and rejected plans are separate from combat results");
        check(PvpMatchDiagnostics.Selection(0, true) == RotationCheck.Obstructed &&
            PvpMatchDiagnostics.Selection(565, true) == RotationCheck.Obstructed &&
            PvpMatchDiagnostics.Selection(0, false, true, true) == RotationCheck.Immune &&
            PvpMatchDiagnostics.Selection(0, false, false, true) == RotationCheck.Distant &&
            PvpMatchDiagnostics.Selection(0, false) == RotationCheck.NoEnemy &&
            PvpMatchDiagnostics.Selection(565, false) == RotationCheck.Turn &&
            PvpMatchDiagnostics.Selection(566, false) == RotationCheck.OutOfRange, "native target diagnostics");
        check(diagnostics.Capacity == 0, "unknown gauge until first reading");
        for (int units = 0; units <= 2900; units += 100)
            diagnostics.SampleGauge(units * 30L,units,3000);
        check(diagnostics.Peak == 2900 && diagnostics.Capacity == 3000 && diagnostics.FullMs == 0,
            "86-second match ends one tick short");
        diagnostics.SampleGauge(90000,3000,3000);
        diagnostics.SampleGauge(90200,3000,3000);
        diagnostics.SampleGauge(90350,0,3000);
        diagnostics.SampleGauge(93000,3000,3000);
        diagnostics.SampleGauge(93300,0,0);
        diagnostics.SampleGauge(95000,3000,3000);
        diagnostics.SampleGauge(97000,3000,3000);
        diagnostics.SampleGauge(97200,0,3000);
        check(diagnostics.Peak == 3000 && diagnostics.FullMs == 550, "full gauge duration excludes long gaps");
        check(!diagnostics.HasChecks, "no elixir observations from gauge sampling alone");
        diagnostics.Observe(ElixirCheck.Moving);
        check(diagnostics.HasChecks, "keep elixir observations even without an action");
        diagnostics.Observe(ElixirCheck.Player);
        diagnostics.Observe(ElixirCheck.Npc);
        diagnostics.Observe(ElixirCheck.Waiting,950);
        diagnostics.Observe(ElixirCheck.Busy);
        diagnostics.Observe(ElixirCheck.Submitted,1040);
        check(diagnostics.BestRestMs == 1040 && diagnostics.Count(ElixirCheck.Player) == 1 &&
            diagnostics.Count(ElixirCheck.Npc) == 1 && diagnostics.Count(ElixirCheck.Submitted) == 1,
            "rest time and reasons stay distinct");
        var rest = new PvpRestWindow();
        check(!PvpRestWindow.NeedsRecovery(60,60,10000,10000) &&
            !PvpRestWindow.NeedsRecovery(0,60,1000,10000), "elixir skips full and dead players");
        check(PvpRestWindow.NeedsRecovery(59,60,10000,10000) &&
            PvpRestWindow.NeedsRecovery(60,60,9999,10000), "missing HP or MP");
        for (int ms=0;ms<1000;ms+=100)
            check(!rest.Ready(ms, default, false, false), "continuous second of rest required");
        check(rest.Ready(1000, default, false, false), "elixir after one second");
        check(!rest.Ready(1100, default, false, true) && !rest.Ready(1200, default, false, false),
            "enemy arrival resets rest");
        check(!rest.Ready(1300, default, true, false) && !rest.Ready(1400, default, false, false),
            "movement resets rest");
        for (int ms=1500;ms<2400;ms+=100) rest.Ready(ms, default, false, false);
        check(!rest.Ready(2400, System.Numerics.Vector3.UnitX, false, false), "forced displacement resets rest");
        check(!rest.Ready(3500, System.Numerics.Vector3.UnitX, false, false), "missing frames cannot certify safety");
        rest.Reset();
        check(!rest.Ready(3600, default, false, false), "no carry across a zone or toggle");
        foreach (var zone in new uint[]{18,39})
        {
            check(SpeedStarReady(zone,43249,false,false,0), "Speed Star can support without an enemy");
            check(SpeedStarReady(zone,43249,false,true,1), "weave Speed Star in combat");
            check(!SpeedStarReady(zone,43249,false,true,0) && !SpeedStarReady(zone,43249,false,true,.2f),
                "do not delay attacks");
            check(!SpeedStarReady(zone,43249,true,true,1) && !SpeedStarReady(zone,43250,false,true,1),
                "do not overwrite haste or change role actions");
        }
        foreach (var zone in new uint[]{0,1,28,37})
            check(!SpeedStarReady(zone,43249,false,true,1), "no Speed Star in CC, Den or unknown modes");
        check(!CanSprint(false, []) && CanSprint(true, []), "moving only");
        foreach (var id in new uint[]{1342,2996,2997,3125,4385,1095,4478,3054,3673})
            check(!CanSprint(true,[id]), $"avoid toggling sprint, buff or guard {id}");
        check(!CanSprint(true,[2997]) && !CanSprint(true,[2996]) && CanSprint(true,[]) && !CanSprint(true,[1342]),
            "respawn boost transitions to field boost then Sprint once");

        var guard = new PvpMatchStats();
        guard.Submit(0, Guard, 1, true);
        check(!guard.Receive(new(150, Guard, 2, 579)) && guard.Waiting(450, 1) && guard.GuardReadyAt == 1500,
            "a different rejection never releases Guard");
        check(guard.Receive(new(214, Guard, 1, 579)) && guard.Waiting(413, 1) &&
            !guard.Waiting(414, 1) && guard.GuardReadyAt == 414, "matched rejection allows timely Guard reevaluation");
        guard.Submit(450, Guard, 2, true);
        check(guard.Receive(new(590, Guard, 2, 579)) && guard.Waiting(1549, 2) &&
            !guard.Waiting(1550, 2) && guard.GuardReadyAt == 1950, "no repeated fast retries");
        guard.Submit(2500, Guard, 3, true);
        check(guard.Receive(new(2700, Guard, 3)) && guard.Waiting(3599, 3) &&
            !guard.Waiting(3600, 3) && guard.GuardReadyAt == 4000, "confirmed Guard retains both delays");
        guard.Submit(4100, Guard, 4, true);
        check(guard.Waiting(5199, 4) && !guard.Waiting(5200, 4) && guard.GuardReadyAt == 5600,
            "missing response keeps normal Guard delays");
        guard.Submit(5700, Guard, 5, true);
        check(guard.Receive(new(5750, Guard, 4, 579)) && guard.GuardReadyAt == 7200 && guard.Waiting(6799, 5),
            "a late response cannot cancel the next Guard hold");
        check(guard.Receive(new(5800, Guard, 0, 579)) && guard.GuardReadyAt == 6000 &&
            !guard.Waiting(6000, 5), "a unique sequence-less rejection can release the current Guard delay");
        var stats = new PvpMatchStats();
        stats.Submit(0, 29404, 0, false);
        check(stats.Rows[29404].LocalRejects == 1 && stats.Rows[29404].Unknown == 0, "immediate rejection");
        stats.Submit(1000,29415,8,true);
        foreach (var gap in new[] {196,198,212,201})
            check(stats.Waiting(1000+gap,7), "no subsequent turret at 200ms");
        check(stats.Waiting(1800,7) && !stats.Waiting(3400,7), "bounded LB wait");
        check(!stats.Receive(new(1200,29415,9)) && !stats.Receive(new(1300,29415,0,Hits:1,Damage:40000)),
            "unmatched manual attacks excluded");
        stats.Submit(3500,29415,10,true);
        check(stats.Receive(new(3710,29415,10)) && !stats.Waiting(3711,9), "received confirmation");
        check(stats.Receive(new(5000,29415,0,Hits:1,Damage:40000)) &&
            !stats.Receive(new(5001,29415,0,Hits:1,Damage:40000)), "deferred damage counted once");
        var lb = stats.Rows[29415];
        check(lb.Attempts == 2 && lb.Unknown == 1 && lb.Confirmed == 1 && lb.Hits == 1 && lb.Damage == 40000,
            "missing response kept distinct from failure");
        stats.Submit(5100,29412,11,true);
        check(!stats.Receive(new(5210,29412,12,579)) && !stats.Receive(new(5210,29406,0,579)) &&
            stats.Receive(new(5210,29412,0,579)), "sequence-less rejection matches a recent matching action only");
        check(stats.Waiting(5600,11) && !stats.Waiting(5750,11), "579 backoff");
        stats.Submit(6000,29412,12,true);
        stats.Receive(new(6200,29412,12));
        check(!stats.Receive(new(9600,29413,0,Hits:1,Damage:8000)), "not another turret");
        stats.Receive(new(9600,29413,0,Hits:2,Damage:16000,OwnedTurret:true));
        stats.Receive(new(11600,29413,0,Hits:1,Damage:8000,OwnedTurret:true));
        check(!stats.Receive(new(20000,29413,0,Hits:2,Damage:16000,OwnedTurret:true)), "turret timeout");
        var tower = stats.Rows[29412];
        check(tower.Attempts == 2 && tower.ServerRejects == 1 && tower.Confirmed == 1 &&
            tower.Hits == 3 && tower.Damage == 24000, "credit the owner's turret");
        stats.Submit(21000,29409,13,true);
        stats.Receive(new(21300,29409,13));
        stats.Receive(new(27000,29410,0,Hits:2,Damage:36000));
        check(stats.Rows[29409].Damage == 36000, "Wildfire belongs to initial cast");
        stats.Submit(28000,29402,14,true);
        check(stats.Waiting(28500,13) && !stats.Waiting(28500,14) && !stats.Waiting(30000,13),
            "native handled sequence releases a pending action");
        check(!stats.Receive(new(30900,29402,0,579)), "no late sequence-less attribution");
        stats.Submit(31000,29402,15,true);
        check(!stats.Receive(new(31200,29406,15)) && stats.Receive(new(31300,29402,15,562)),
            "match sequence and ID");
        TestSheltron(check);
        TestScream(check);
        TestSummons(check);
        TestSupplementRejections(check);
    }

    private static void TestSupplementRejections(Action<bool,string> check)
    {
        var stats = new PvpMatchStats();
        stats.Submit(1000, Purify, 1, true);
        check(stats.Receive(new(1170, Purify, 1, 579)) && stats.SupplementReadyAt(Purify, 2500) == 1670 &&
            stats.Waiting(1669, 1) && !stats.Waiting(1670, 1), "Purify rechecks only after the 579 backoff");
        check(stats.SupplementReadyAt(Purify, 1500) == 1500 && stats.SupplementReadyAt(Recuperate, 2050) == 2050,
            "recheck cannot extend a shorter hold or affect other actions");
        stats.Submit(1700, Recuperate, 2, true);
        check(stats.Receive(new(1900, Recuperate, 2, 579)) && stats.SupplementReadyAt(Recuperate, 2750) == 2400,
            "Recuperate has an independent fast recheck");
        stats.Submit(2400, Purify, 3, true);
        check(stats.Receive(new(2600, Purify, 3, 579)) && stats.SupplementReadyAt(Purify, 3900) == 3900,
            "no repeated fast recheck inside two seconds");
        stats.Submit(3900, Purify, 4, true);
        check(stats.Receive(new(4100, Purify, 4, 579)) && stats.SupplementReadyAt(Purify, 5400) == 4600,
            "Purify recheck becomes available again");
        check(!stats.Receive(new(4200, Purify, 4, 579)) && stats.SupplementReadyAt(Purify, 5400) == 5400,
            "duplicate reply cannot release a hold");

        foreach (var reply in new PvpMatchStats.Reply[] {
            new(1200, Purify, 1), new(1200, Purify, 1, 582), new(1200, Purify, 2, 579),
            new(1200, Purify, 0, 579), new(2001, Purify, 1, 579), new(1200, Sprint, 1, 579) })
        {
            var other = new PvpMatchStats();
            other.Submit(1000, reply.Action, 1, true);
            other.Receive(reply);
            check(other.SupplementReadyAt(reply.Action, 3000) == 3000, $"preserve normal hold for {reply}");
        }
        foreach (var accepted in new[] { true, false })
        {
            var later = new PvpMatchStats();
            later.Submit(1000, Recuperate, 1, true);
            later.Submit(1500, Recuperate, 2, accepted);
            check(later.Receive(new(1600, Recuperate, 1, 579)) &&
                later.SupplementReadyAt(Recuperate, 2550) == 2550, $"old 579 after newer attempt, accepted={accepted}");
        }
    }

    private static void TestScream(Action<bool,string> check)
    {
        const uint scream = PvpWarriorPolicy.Scream;
        static PvpMatchStats.Reply Effect(long at, int count = 1) => new(at, scream, 0, ScreamTargets: count);
        var packet = new PvpMatchStats.ScreamEffects();
        packet.Observe(0, 15, 3185, 0x80);
        packet.Observe(0, 15, 1303, 0);
        check(packet.Count == null, "Thrill and target-side effects do not identify a Scream packet");
        packet.Observe(0, 15, 1303, 0x80);
        packet.Observe(0, 14, 3021, 0x80);
        packet.Observe(1, 15, 3021, 0);
        packet.Observe(1, 14, 1345, 0);
        packet.Observe(32, 14, 3021, 0);
        check(packet.Count == 0, "a valid release can have no enemy Guard restrictions");
        packet.Observe(1, 14, 3021, 0);
        packet.Observe(1, 14, 3021, 0);
        packet.Observe(31, 14, 3021, 0);
        check(packet.Count == 2, "count each target slot once including the final slot");

        var stats = new PvpMatchStats();
        check(!stats.Receive(new(100, scream, 7)) && !stats.Receive(Effect(1300)) && stats.ScreamText == "",
            "a manual Scream does not open a window or appear in another job's report");
        stats.Submit(2000, scream, 8, true);
        check(stats.Receive(new(2200, scream, 8, 579)) && !stats.Receive(Effect(3400)) &&
            stats.ScreamText == "", "rejected Scream has no effect credit");
        stats.Submit(4000, scream, 9, true);
        check(!stats.Receive(Effect(4050)) && stats.Receive(new(4100, scream, 9)) &&
            !stats.Receive(new(4200, scream, 9)) && !stats.Receive(Effect(4099)) &&
            !stats.Receive(Effect(4599)) && !stats.Receive(new(5200, scream, 0)) &&
            !stats.Receive(Effect(5200) with { OwnedPet = true }) &&
            !stats.Receive(Effect(5200) with { OwnedTurret = true }) &&
            !stats.Receive(Effect(5200) with { Error = 579 }) &&
            !stats.Receive(Effect(5200, -1)) && !stats.Receive(Effect(5200, 33)),
            "exclude premature, unmarked, pet, rejected and invalid Scream replies");
        check(stats.Receive(Effect(5286, 2)) && !stats.Receive(Effect(5287, 2)) &&
            stats.ScreamText.Contains("怒号禁防 2 人次，效果回执 1/1"), "one control packet per automatic Scream");
        stats.Submit(94000, scream, 10, true);
        check(stats.Receive(new(94200, scream, 10)) && !stats.Receive(new(94400, scream, 11)) &&
            !stats.Receive(Effect(95400)), "a later manual Scream invalidates the pending window");
        stats.Submit(184000, scream, 12, true);
        check(stats.Receive(new(184200, scream, 12)) && !stats.Receive(Effect(186701)),
            "an expired Scream effect stays unobserved");
        stats.Submit(274000, scream, 13, true);
        check(stats.Receive(new(274200, scream, 13)) && stats.Receive(Effect(275343, 0)) &&
            stats.ScreamText.Contains("怒号禁防 2 人次，效果回执 2/4") &&
            stats.Rows[scream] is { Confirmed: 4, ServerRejects: 1, Hits: 0, Damage: 0 },
            "distinguish zero victims from missing replies without inflating damage hits");
    }

    private static void TestSheltron(Action<bool,string> check)
    {
        const uint shield = PvpPaladinPolicy.Sheltron;
        var stats = new PvpMatchStats();
        static PvpMatchStats.Reply Burst(long at) => new(at, 29068, 0, Hits: 1, Damage: 13860);
        stats.Submit(0, shield, 1, true);
        check(!stats.Receive(Burst(100)) && !stats.Receive(new(120, shield, 2)) &&
            !stats.Receive(Burst(4120)), "unconfirmed or manual shield cannot claim a burst");
        stats.Submit(16000, shield, 3, true);
        check(stats.Receive(new(16100, shield, 3, 579)) && !stats.Receive(Burst(20100)),
            "rejected shield gives no credit");
        stats.Submit(32000, shield, 4, true);
        check(stats.Receive(new(32200, shield, 4)) && !stats.Receive(Burst(32199)) &&
            !stats.Receive(Burst(35000)), "shield damage requires the four-second expiry");
        var hit = Burst(36281);
        check(!stats.Receive(hit with { OwnedPet = true }) && !stats.Receive(hit with { OwnedTurret = true }) &&
            !stats.Receive(hit with { Sequence = 4 }) && !stats.Receive(hit with { Error = 562 }) &&
            !stats.Receive(hit with { Damage = 0 }) && !stats.Receive(hit with { Hits = 0 }),
            "Holy Sheltron only credits the owner's unsequenced damage");
        check(stats.Receive(hit) && !stats.Receive(hit) && !stats.Receive(Burst(36300)),
            "credit a single delayed burst");
        stats.Submit(48000, shield, 5, true);
        check(stats.Receive(new(48100, shield, 5)) && !stats.Receive(new(48500, shield, 6)) &&
            !stats.Receive(Burst(52100)), "manual shield cancels the previous attribution");
        stats.Submit(64000, shield, 7, true);
        check(stats.Receive(new(64100, shield, 7)) && !stats.Receive(Burst(68601)),
            "expired shield cannot claim later damage");
        stats.Submit(80000, shield, 8, true);
        check(stats.Receive(new(80200, shield, 8)) && stats.Receive(Burst(84187) with { Hits = 2, Damage = 120 }) &&
            stats.Rows.Count == 1 && stats.Rows[shield] is
                { Attempts: 6, Confirmed: 4, Unknown: 1, ServerRejects: 1, Hits: 3, Damage: 13980 },
            "all targets credit the automatic shield without creating another attempt");
    }

    private static void TestSummons(Action<bool,string> check)
    {
        var stats = new PvpMatchStats();
        static PvpMatchStats.Reply Pet(long at, uint id) =>
            new(at, id, 0, Hits: 1, Damage: 8000, OwnedPet: true);
        stats.Submit(0, Smn.Bahamut, 10, true);
        check(!stats.Receive(Pet(100, 29675)) && stats.Receive(new(200, Smn.Bahamut, 10)) &&
            stats.Receive(new(950, Smn.Bahamut, 0)), "only a matched summon opens a window");
        var wave = Pet(1500, 29676);
        check(!stats.Receive(wave with { OwnedPet = false }) &&
            !stats.Receive(wave with { OwnedPet = false, OwnedTurret = true }) &&
            !stats.Receive(wave with { Sequence = 10 }) && !stats.Receive(wave with { Error = 562 }) &&
            !stats.Receive(wave with { Damage = 0 }) && !stats.Receive(wave with { Hits = 0 }),
            "only owned sequence-less pet damage counts");
        check(!stats.Receive(Pet(199, 29675)) && !stats.Receive(Pet(1500, 29681)) &&
            !stats.Receive(Pet(1500, Smn.Deathflare)), "reject early effects, other pets and player follow-ups");
        check(stats.Receive(Pet(3400, 29675) with { Hits = 2, Damage = 40000 }) &&
            stats.Receive(Pet(18200, 29676)) && !stats.Receive(Pet(20201, 29676)) &&
            stats.Rows[Smn.Bahamut] is { Attempts: 1, Confirmed: 1, Hits: 3, Damage: 48000 },
            "Demi-Bahamut attacks credit the original cast during its 20 seconds");
        stats.Submit(90000, Smn.Phoenix, 20, true);
        check(stats.Receive(new(90200, Smn.Phoenix, 20, 579)) && !stats.Receive(Pet(90400, 29681)),
            "rejected summon gives no pet credit");
        stats.Submit(92000, Smn.Phoenix, 21, true);
        check(stats.Receive(new(92200, Smn.Phoenix, 21)) && !stats.Receive(Pet(93000, 29680)) &&
            !stats.Receive(Pet(93000, 29675)) && stats.Receive(Pet(96000, 29681) with { Damage = 4000 }) &&
            stats.Rows[Smn.Phoenix] is { Attempts: 2, ServerRejects: 1, Confirmed: 1, Hits: 1, Damage: 4000 },
            "only Scarlet Flame counts for Demi-Phoenix, not its healing or another summon");
        check(!stats.Receive(new(98000, Smn.Bahamut, 22)) && !stats.Receive(Pet(99000, 29681)) &&
            !stats.Receive(Pet(99000, 29675)), "manual summon invalidates the previous type without claiming the new one");
        stats.Submit(190000, Smn.Bahamut, 30, true);
        check(stats.Receive(new(190200, Smn.Bahamut, 30)) && !stats.Receive(new(191000, Smn.Bahamut, 31)) &&
            !stats.Receive(Pet(194000, 29676)), "unmatched same-type cast ends attribution");
        stats.Submit(200000, Smn.Comet, 32, true);
        check(stats.Receive(new(202700, Smn.Comet, 32)) &&
            stats.Receive(new(203200, Smn.Comet, 0, Hits: 2, Damage: 40000)) &&
            stats.Rows[Smn.Comet] is { Confirmed: 1, Hits: 2, Damage: 40000 } && stats.Rows.Count == 3,
            "Comet is an independent cast and pet effects never create rows");
    }
}
