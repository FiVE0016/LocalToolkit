using LocalToolkit;
using static LocalToolkit.PvpTargetPolicy;
using Full = LocalToolkit.PvpFullRotation;

internal static class DuelTests
{
    private const uint Self = 0x10203040, Opponent = Self + 1, Other = Self + 2, Wood = 0x40001001;
    private static readonly PvpDuel Ring = new(0, true, false);
    private static readonly PvpDuel Countdown = new(Opponent, true, false);
    private static readonly PvpDuel Active = new(Opponent, true, true);

    internal static void Run(Action<bool, string> check)
    {
        Targets(check);
        Rotation(check);
        Transitions(check);
    }

    private static void Targets(Action<bool, string> check)
    {
        foreach (uint id in new uint[] { 0, 0xE0000000, uint.MaxValue, Self })
        {
            var duel = new PvpDuel(PvpDuel.ValidId(id, Self), true, true);
            check(duel.Opponent == 0 && !duel.CanFight && !duel.Allows(id) && !duel.AcceptsSubmission(0, id),
                $"Missing, sentinel or local opponent cannot arm a duel: {id}");
        }
        check(PvpDuel.ValidId(Opponent, Self) == Opponent && Active.CanFight && Active.Allows(Opponent) &&
            Eligible(Den, true, 0, Opponent, Active), "Only the registered duel opponent becomes eligible");
        foreach (uint id in new uint[] { 0, 0xE0000000, uint.MaxValue, Other, Self, Wood })
        {
            check(!Active.Allows(id) && !Eligible(Den, true, 0, id, Active), $"No bystander or invalid ID {id}");
            check(!Active.AcceptsSubmission(Opponent, id) && !Active.AcceptsSubmission(0, id),
                $"Opponent changed before offensive or defensive submission: {id}");
        }
        check(Active.AcceptsSubmission(Opponent, Opponent) && Active.AcceptsSubmission(0, Opponent) &&
            !Active.AcceptsSubmission(Other, Opponent) && !Active.AcceptsSubmission(Wood, Opponent) &&
            !Active.AcceptsSubmission((1UL << 32) | Opponent, Opponent), "Recheck the entire victim ID at submission");
        foreach (var duel in new[] { Ring, Countdown, Countdown with { InArea = false }, Active })
            check(duel.BlocksPractice && !Eligible(Den, false, Dummy, Wood, duel) &&
                !Eligible(Den, false, Dummy, Opponent, duel) && !Eligible(Den, false, Dummy + 1, Wood, duel),
                "Never borrow a dummy or other NPC while entering, awaiting or fighting a duel");
        check(!Countdown.Allows(Opponent) && !Eligible(Den, true, 0, Opponent, Countdown) &&
            !Countdown.AcceptsSubmission(Opponent, Opponent), "A named but unattackable opponent cannot be attacked");
        check(Eligible(Den, false, Dummy, Wood) && !Eligible(Den, true, 0, Other) &&
            !Eligible(Den, false, Dummy + 1, Wood), "Ordinary practice still accepts only the training dummy");
        check(Eligible(431, true, 0, Other, Active) && !Eligible(431, false, Dummy, Wood, Active) &&
            !Eligible(0, true, 0, Opponent, Active), "Stale duel state cannot change match or unknown-zone targets");
    }

    private static void Rotation(Action<bool, string> check)
    {
        static bool Rotate(PvpDuel duel, bool practice = false, bool enabled = true, bool drawn = true,
            bool cast = false, bool queued = false, bool locked = false, bool guard = false, bool manual = false,
            bool sheathed = false, bool pvp = true, uint zone = Den) =>
            MayRotate(enabled, pvp, zone, practice, drawn, cast, queued, locked, guard, manual, sheathed, duel);
        foreach (bool practice in new[] { false, true })
        {
            check(Rotate(Active, practice) && !Rotate(Ring, practice) && !Rotate(Countdown, practice),
                $"A live duel is independent of practice opt-in ({practice})");
            check(!Rotate(Active, practice, enabled: false) && !Rotate(Active, practice, pvp: false) &&
                !Rotate(Active, practice, zone: 0), "Duel eligibility cannot bypass session or territory gates");
        }
        check(!Rotate(Active, drawn: false) && Rotate(Active, drawn: false, sheathed: true) &&
            !Rotate(Active, cast: true) && !Rotate(Active, queued: true) && !Rotate(Active, locked: true) &&
            !Rotate(Active, guard: true) && !Rotate(Active, manual: true), "Duel respects ordinary combat pauses");
        check(!Rotate(default) && Rotate(default, practice: true) && Rotate(Countdown, zone: 431),
            "Practice is opt-in and countdown state does not affect a regular match");
        check(Full.Enabled(true, true, false, Den, false, true) && !Full.Enabled(true, true, true, Den, false, false) &&
            !Full.Enabled(false, true, false, Den, false, true) && !Full.Enabled(true, false, false, Den, false, true) &&
            !Full.Enabled(true, true, false, Den, true, true), "Only a live duel can run the enabled full rotation in the Den");
        check(!Full.Enabled(true, true, false, 431, false, true) && !Full.Enabled(true, true, true, 0, false, true) &&
            Full.Enabled(true, true, true, 431, false, false), "The duel flag never authorizes ordinary territory combat");
    }

    private static void Transitions(Action<bool, string> check)
    {
        var scene = new PvpScene();
        bool enabled = true;
        bool Observe(PvpDuel duel, uint zone = Den, bool match = false) =>
            enabled = scene.Observe(zone, match, duel) ?? enabled;

        check(!Observe(default) && !scene.Started, "Entering the Den does not start dummy practice");
        enabled = SessionSwitch("on", enabled) == true;
        check(Observe(default) && !Observe(Ring), "Manual practice persists until entering the duel area");
        check(!Observe(Countdown) && !scene.Started && Observe(Active) && scene.Started,
            "Duel starts on the first attackable frame, not the invitation or countdown");
        enabled = SessionSwitch("toggle", enabled) == true;
        check(!Observe(Active) && !Observe(Countdown) && !scene.Duel.CanFight && scene.Started &&
            !Observe(Active), "A manual pause survives temporary loss of attackability in the same duel");
        check(!Observe(Countdown with { Opponent = Other }) && !scene.Started &&
            Observe(Active with { Opponent = Other }) && scene.Duel.Opponent == Other,
            "New opponent in the same zone gets a fresh start after the countdown");
        check(!Observe(Ring) && !scene.Started && scene.Duel.BlocksPractice && !Observe(default),
            "Ending a duel never automatically resumes dummy attacks");
        enabled = SessionSwitch("on", enabled) == true;
        check(Observe(default) && !scene.Duel.BlocksPractice && Eligible(Den, false, Dummy, Wood, scene.Duel),
            "Manual practice can resume outside the ring");
        check(Observe(Active) && !Observe(default), "Direct transition from live duel to outside the ring stops rotation");
        check(!Observe(default, 431) && Observe(default, 431, true), "Regular PvP starts when the match becomes ready");
        enabled = SessionSwitch("off", enabled) == true;
        check(!Observe(default, 431, true) && !Observe(default, 0) && !Observe(default, 431, true),
            "Repeated match observations and a transient zone gap respect manual off");
        check(Observe(default, 1032, true) && !Observe(default), "A new match starts once and returning to the Den stops");
        scene.Reset();
        check(Observe(Active) && scene.Started, "Loading into an already active duel works without a countdown");
        scene.Reset();
        check(!scene.Started && scene.Duel == default, "Logout clears duel state");
    }
}
