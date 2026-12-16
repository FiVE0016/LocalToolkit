using LocalToolkit;

internal static class AwarenessTests
{
    internal static void Run(Action<bool, string> check)
    {
        var a = new PvpAwareness();
        check(!a.Active && a.Contacts.IsEmpty && float.IsNaN(a.SafeAngle), "no stale awareness at startup");

        void Enemy(uint id, float x, float z, bool aim = false, bool guard = false, bool immune = false, uint job = 21)
            => a.Add(id, job, x, z, 80, true, aim, guard, immune);
        void Ally(uint id) => a.Add(id, 24, -10, 0, 90, false, false, false, false);
        a.Begin(1000, 1f);
        Enemy(2, 25, 0, true);
        Enemy(2, 0, 1, true);
        Enemy(3, 26, 0, true);
        Enemy(4, 40, 0, true);
        Enemy(5, 100, 0);
        Enemy(6, 100.1f, 0);
        Enemy(7, float.NaN, 0);
        Enemy(0, 1, 1);
        Ally(9);
        a.Used(970, 2, PvpAbilityPolicy.Guard, 50);
        a.Used(990, 2, PvpAbilityPolicy.Guard, 50);
        a.Used(999, 2, PvpAbilityPolicy.Guard, 0);
        a.Used(995, 3, 29083, 5);
        a.Used(999, 4, PvpAbilityPolicy.Purify, 7);
        a.Used(999, 5, 29499, 8);
        a.Used(999, 9, 29083, 9);
        a.Complete(95);
        check(a.Active && a.Contacts.Length == 5 && a.Heading == 1f, "100m radar, valid unique contacts");
        check(a.Allies == 1 && a.Enemies == 1 && a.Targeting == 2, "nearby and aim radii are distinct");
        check(a.RadarCounts(5) == (0, 0) && a.RadarCounts(10) == (0, 1) && a.RadarCounts(25) == (1, 1) &&
            a.RadarCounts(40) == (3, 1) && a.RadarCounts(100) == (4, 1), "job radar counts include the exact boundary");
        check(a.Enemies == 1 && a.Allies == 1, "custom radar reach does not change tactical danger counts");
        check(!a.ShouldGuard && !a.Danger && !a.Retreat, "two targets alone are not incoming damage");
        check(a.Contacts[0].GuardAgo == .03f && !a.Exposed(2), "duplicate confirmations do not restart Guard");
        check(a.Contacts[1].LimitAgo == .005f && a.Contacts[2].PurifyAgo == .001f,
            "enemy cooldowns represent observed usage times");
        check(a.Contacts[3].LimitAgo == -1 && a.Contacts[4].LimitAgo == -1, "ignore followups and allied LBs");

        a.Begin(2500, 0);
        Enemy(2, 5, 0, true, true);
        Enemy(3, 6, 0, true);
        Enemy(4, 7, 0, true, false, true);
        Ally(9);
        Ally(10);
        a.Hit(2300, 2, 1, 1, true);
        a.Hit(2350, 2, 1, 1, false);
        a.Hit(2400, 3, 1, 1, false);
        a.Hit(2460, 4, 9, 1, true);
        a.Hit(2420, 9, 2, 1, true);
        a.Hit(2430, 9, 3, 1, true);
        a.Hit(2420, 9, 4, 1, true);
        a.Hit(2420, 10, 3, 1, true);
        a.Hit(2440, 10, 4, 1, false);
        a.Hit(2450, 1, 3, 1, true);
        a.Complete(48);
        check(a.Targeting == 3 && a.Attackers == 2 && a.ShouldGuard && a.Danger, "unique incoming sources preempt burst");
        check(!a.Exposed(2) && !a.Exposed(4), "active Guard and immunity veto burst");
        check(a.Focus(3) == 2 && a.Focus(2) == 0 && a.Focus(4) == 0 && a.Focus(1) == 0,
            "one newest single-target vote per other allied player");
        check(MathF.Abs(a.SafeAngle + MathF.PI / 2) < .001f, "safe heading opposite east-side pressure");

        a.Begin(3900, 0);
        Enemy(2, 5, 0);
        Enemy(3, 6, 0);
        Enemy(4, 7, 0);
        a.Complete(60);
        check(a.Attackers == 0 && a.Retreat && a.Danger && !a.ShouldGuard, "outnumbered, expired damage, no automatic Guard");
        check(a.Exposed(2) && a.Exposed(4) && !a.Exposed(3), "guard ended and purification elapsed");
        check(a.Focus(3) == 0, "despawned allies no longer vote");

        a.Begin(12000, 0);
        Enemy(2, 5, 0);
        Enemy(3, 6, 0, job: 24);
        a.Complete(100);
        check(!a.Exposed(2) && !a.Exposed(4) && a.Contacts[1].LimitAgo == -1, "burst opportunities expire and jobs reset");
        a.Begin(32000, 0);
        Enemy(2, 5, 0);
        a.Complete(15);
        check(a.Contacts[0].GuardAgo == -1 && a.Retreat && !a.ShouldGuard, "retreat at low HP without wasting Guard");
        a.Reset();
        check(!a.Active && !a.Danger && a.Contacts.IsEmpty && a.Attackers == 0 && a.Focus(2) == 0, "zone or login resets");
        a.Begin(33000, 0);
        Enemy(2, 1, 0);
        a.Complete(0);
        check(!a.Active && a.Contacts.IsEmpty, "death clears state");

        const uint guard = PvpAbilityPolicy.Guard, purify = PvpAbilityPolicy.Purify;
        var packet = PvpAwareness.ObservationKey(guard, 0, 8, true);
        check(packet > uint.MaxValue && PvpAwareness.ObservationKey(guard, 8, 9, false) == 8,
            "targeted server effects can fill a missing source sequence without collisions");
        check(PvpAwareness.ObservationKey(guard, 0, 8, false) == 0 &&
              PvpAwareness.ObservationKey(guard, 0, 0, true) == 0 &&
              PvpAwareness.ObservationKey(29499, 0, 8, true) == 0,
            "ignore empty global replies, unnumbered effects and LB followups");
        a.Begin(40000, 0);
        Enemy(2, 5, 0, guard: true);
        Enemy(3, 5, 0);
        Enemy(4, 5, 0);
        a.Used(39990, 4, guard, packet);
        a.Used(39995, 4, purify, PvpAwareness.ObservationKey(purify, 0, 9, true));
        a.Used(39998, 4, 29083, 10);
        a.Complete(100);
        check(a.Contacts[0].Guarding && a.Contacts[0].GuardAgo < 0, "already guarding on first sight leaves use time unknown");
        check(a.Contacts[2].GuardAgo == .01f && a.Contacts[2].PurifyAgo == .005f, "fallback guard and purify are independent");
        a.Begin(40100, 0);
        Enemy(2, 5, 0, guard: true);
        Enemy(3, 5, 0, guard: true);
        Enemy(4, 5, 0, guard: true);
        a.Complete(100);
        check(a.Contacts[0].GuardAgo < 0 && a.Contacts[1].GuardAgo == 0 && !a.Exposed(3),
            "only a continuous rising edge records Guard, with no vulnerability while active");
        check(a.Contacts[2].GuardAgo == .11f, "Guard status does not overwrite earlier effect time");
        a.Begin(41300, 0);
        Enemy(2, 5, 0);
        Enemy(3, 5, 0);
        Enemy(4, 5, 0);
        a.Used(41200, 3, guard, packet);
        a.Used(41250, 4, 29083, PvpAwareness.ObservationKey(29083, 0, 11, true));
        a.Complete(100);
        check(!a.Exposed(2) && a.Exposed(3) && a.Contacts[1].GuardAgo == 1.2f,
            "deduplicate a late effect after an observed Guard transition");
        check(a.Contacts[2].LimitAgo == 1.302f, "delayed Scream effect cannot restart LB timer");
        a.Begin(48000, 0);
        Enemy(2, 5, 0, guard: true);
        Enemy(4, 5, 0);
        a.Used(47950, 4, guard, packet);
        a.Complete(100);
        check(a.Contacts[0].GuardAgo < 0 && a.Contacts[1].GuardAgo == 8.01f,
            "scan gaps break edge detection and replayed sequence remains ignored");
    }
}
