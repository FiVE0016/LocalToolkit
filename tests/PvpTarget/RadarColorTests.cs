using LocalToolkit;

internal static class RadarColorTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(PvpRadarColors.TeamFor(true, 0) == PvpRadarTeam.Maelstrom &&
            PvpRadarColors.TeamFor(true, 1) == PvpRadarTeam.Adder &&
            PvpRadarColors.TeamFor(true, 2) == PvpRadarTeam.Flames &&
            PvpRadarColors.TeamFor(true, 4) == PvpRadarTeam.Unknown &&
            PvpRadarColors.TeamFor(false, 0) == PvpRadarTeam.Unknown &&
            PvpRadarColors.TeamFor(false, 2) == PvpRadarTeam.Unknown, "battalions only represent companies in Frontline");
        // Distinct custom values expose any hard-coded colors or swapped ring settings.
        var colors = new PvpRadarColors
        {
            Flames = 0xFF010101, Maelstrom = 0xFF020202, Adder = 0xFF030303,
            InRange = 0xFF040404, Threat = 0xFF050505, Enemy = 0xFF060606, Ally = 0xFF070707,
            InnerClear = 0xFF080808, InnerAlert = 0xFF090909, OuterClear = 0xFF101010, OuterAlert = 0xFF111111,
        };
        var view = new PvpAwareness();
        void Add(uint id, float x, float z, PvpRadarTeam team, bool enemy = true, bool aimed = false) =>
            view.Add(id, 21, x, z, 90, enemy, aimed, false, false, team);
        (uint Color, bool Threat) Marker(int index, int range) => colors.Marker(view.Contacts[index], range);

        view.Begin(1000, 0);
        Add(2, -3, -4, PvpRadarTeam.Adder, enemy: false, aimed: true);
        Add(3, 1, 0, PvpRadarTeam.Unknown, enemy: false);
        Add(4, 100.01f, 0, PvpRadarTeam.Maelstrom);
        view.Complete(100);
        check(view.Contacts.Length == 2 && colors.Rings(view, 5) == (colors.InnerClear, colors.OuterClear),
            "allies and enemies beyond 100 m cannot light either ring");
        check(Marker(0, 5) == (colors.Adder, false) && Marker(1, 5) == (colors.Ally, false),
            "allies keep their faction or fallback even inside reach and aiming at the player");

        view.Begin(2000, 0);
        Add(5, 60, -80, PvpRadarTeam.Flames);
        Add(6, 0, -40, PvpRadarTeam.Maelstrom);
        Add(7, -40, 0, PvpRadarTeam.Adder);
        Add(8, 40, 0, PvpRadarTeam.Unknown);
        view.Complete(100);
        check(colors.Rings(view, 25) == (colors.InnerClear, colors.OuterAlert) &&
            colors.Rings(view, 100) == (colors.InnerAlert, colors.OuterAlert),
            "only outer ring warns until enemies enter the selected range");
        check(Marker(0, 25) == (colors.Flames, false) && Marker(1, 25) == (colors.Maelstrom, false) &&
            Marker(2, 25) == (colors.Adder, false) && Marker(3, 25) == (colors.Enemy, false),
            "each faction and the unknown hostile fallback have independent colors");
        check(Marker(0, 99) == (colors.Flames, false) && Marker(0, 100) == (colors.InRange, false) &&
            Marker(3, 40) == (colors.InRange, false), "range takes priority over faction and fallback at the exact edge");

        view.Begin(3000, 0);
        Add(5, -3, 4, PvpRadarTeam.Flames);
        view.Complete(100);
        check(colors.Rings(view, 5) == (colors.InnerAlert, colors.OuterAlert) &&
            colors.Rings(view, 4) == (colors.InnerClear, colors.OuterAlert) &&
            Marker(0, 5) == (colors.InRange, false), "a single close enemy lights both rings without being a threat");

        view.Begin(4000, 0);
        Add(5, 20, 0, PvpRadarTeam.Flames, aimed: true);
        Add(6, 30, 40, PvpRadarTeam.Maelstrom, aimed: true);
        Add(7, 0, 30, PvpRadarTeam.Adder, aimed: true);
        view.Complete(100);
        check(!view.ShouldGuard && view.Targeting == 2 && view.Attackers == 0 &&
            Marker(0, 20) == (colors.Threat, true) && Marker(2, 30) == (colors.Threat, true),
            "aiming is highlighted without an automatic Guard recommendation");
        check(Marker(0, 5) == (colors.Flames, false) && Marker(1, 49) == (colors.Maelstrom, false) &&
            Marker(1, 50) == (colors.Threat, true) && view.Targeting == 2,
            "custom reach can show a distant lock without widening the 30 m tactical count");

        const long hit = 5000;
        void Scan(long now)
        {
            view.Begin(now, 0);
            Add(8, 0, 10, PvpRadarTeam.Unknown);
            if (now == hit) view.Hit(hit, 8, 1, 1, false);
            view.Complete(100);
        }
        Scan(hit);
        check(!view.ShouldGuard && view.Targeting == 0 && Marker(0, 10) == (colors.Threat, true) &&
            Marker(0, 9) == (colors.Enemy, false), "a recent hit alone highlights only in-range attackers");
        Scan(hit + PvpAwareness.ThreatMs);
        check(Marker(0, 10) == (colors.Threat, true), "incoming threat includes the last millisecond");
        Scan(hit + PvpAwareness.ThreatMs + 1);
        check(Marker(0, 10) == (colors.InRange, false), "expired attacker returns to ordinary in-range color");
        view.Reset();
        check(colors.Rings(view, 100) == (colors.InnerClear, colors.OuterClear), "clearing contacts resets both rings");

        foreach (var meters in new[] { 27.99f, 28f, 28.01f, 29f, 30f })
        {
            view.Begin(9000, 0);
            Add(11, meters, 0, PvpRadarTeam.Adder, aimed: true);
            view.Complete(100);
            var inside = meters <= 28;
            check(view.Targeting == 1 && colors.Rings(view, 28) ==
                (inside ? colors.InnerAlert : colors.InnerClear, colors.OuterAlert) &&
                Marker(0, 28) == (inside ? colors.Threat : colors.Adder, inside),
                $"28m MCH radar must remain independent of the guard count at {meters}m");
        }
    }
}
