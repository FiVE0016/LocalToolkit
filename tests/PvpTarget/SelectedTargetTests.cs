using static LocalToolkit.PvpHealerSupport;
using static LocalToolkit.PvpTargetPolicy;

internal static class SelectedTargetTests
{
    internal static void Run(Action<bool, string> check)
    {
        const ulong selected = 0x1_0000_0042;
        check(Preferred(true, selected, selected) && !Preferred(false, selected, selected),
            "selection requires explicit priority");
        check(!Preferred(true, selected, 0x42) && !Preferred(true, 0, 0) &&
            !Preferred(true, 0xE0000000, 0xE0000000), "match the full object ID and ignore empty targets");

        var turn = new Rank(50000, true, 5, selected);
        var ready = new Rank(1000, false, 2, 7, Lethal: true, LimitPriority: 3);
        check(turn.PreferTurnOver(ready, true) && !turn.PreferTurnOver(ready, false),
            "turn for a preferred enemy even with a lethal shot ready elsewhere");
        check(!ready.PreferTurnOver(turn, true) && !turn.PreferTurnOver(turn, true) &&
            !ready.PreferTurnOver(ready, true), "keep a ready target unless the turn gains selection");
        check(ready.PreferTurnOver(default, false) && !default(Rank).PreferTurnOver(default, true),
            "ordinary turns require a candidate when no shot is ready");
        check(turn.BetterTurnThan(default, true, 565, true, 5, -1) &&
            !turn.BetterTurnThan(default, true, 565, true, 4, -1) &&
            !turn.BetterTurnThan(default, true, 580, true, 5, -1),
            "selection cannot turn past reach or a blocking action status");

        Coverage(check);
        Support(check);
    }

    private static void Coverage(Action<bool, string> check)
    {
        static bool Eventide(float distance, float lateral) =>
            CoversSelected(29097, false, 0, 10, distance, .75f, .5f, lateral);

        foreach (var side in new[] { -1, 1 })
            check(Eventide(8, side * 1.5f) && !Eventide(8, side * 1.51f),
                $"Eventide line includes the target hitbox on side {side}");
        check(!Eventide(8, float.NaN), "Eventide requires a valid lateral offset");
        check(Eventide(10.5f, 0) && !Eventide(10.51f, 0), "Eventide still checks length on axis");
        check(CoversSelected(29080, false, 0, 5, 5.5f, .75f, .5f, 4) &&
            !CoversSelected(29080, false, 0, 5, 5.51f, .75f, .5f, 0),
            "circular attacks use the caster center and the target hitbox");
        check(CoversSelected(29513, true, 20, 5, 21.25f, .75f, .5f, 0) &&
            !CoversSelected(29513, true, 20, 5, 21.26f, .75f, .5f, 0),
            "ground placement uses cast range and both hitboxes");
        check(CoversSelected(29662, false, 0, 0, 26.25f, .75f, .5f, 0) &&
            !CoversSelected(29662, false, 0, 0, 26.26f, .75f, .5f, 0) &&
            !CoversSelected(29080, false, 0, 0, 10, .75f, .5f, 0),
            "only Soul Resonance receives the 25y fallback");
        foreach (var distance in new[] { -1, float.NaN, float.PositiveInfinity })
            check(!Eventide(distance, 0), $"ignore invalid selected distance {distance}");
    }

    private static void Support(Action<bool, string> check)
    {
        check(BetterRecipient(7, 7, 70, 8, 10) && !BetterRecipient(7, 8, 10, 7, 70),
            "prefer an eligible selected ally in either scan order");
        check(!BetterRecipient(0, 7, 70, 8, 10) && BetterRecipient(0, 8, 10, 7, 70) &&
            BetterRecipient(9, 8, 10, 7, 70), "ordinary triage when disabled or selection unavailable");
        check(BetterRecipient(7, 8, 70, 0, 0) && BetterRecipient(7, 7, 10, 7, 70) &&
            !BetterRecipient(7, 7, 70, 7, 70), "keep the best action and stable ties for the same recipient");

        check(Allow(29234, 80, 65, false, 2, 1, 8, [3087], [3087], preferred: true) &&
            !Allow(29234, 80, 65, false, 2, 1, 8, [3087], [3087], preferred: false),
            "Deployment Tactics can spread the selected ally's Galvanize over the caster's");
        check(!Allow(29234, 80, 65, false, 2, 1, 8, [3087], [], preferred: true) &&
            !Allow(29234, 80, 65, false, 1, 1, 8, [3087], [3087], preferred: true),
            "selected Deployment Tactics still requires Galvanize and group danger");
        check(Allow(29224, 80, 75, false, 1, 1, 30, [], [], preferred: true) &&
            !Allow(29224, 80, 76, false, 1, 1, 30, [], [], preferred: true) &&
            !Allow(29224, 80, 0, false, 1, 1, 8, [], [], preferred: true) &&
            !Allow(29224, 80, 45, false, 1, 1, 30.01f, [], [], preferred: true),
            "selected heals still require an injured living ally in range");
        check(Allow(43256, 50, 50, true, 2, 1, 0, [], [], preferred: true) &&
            !Allow(43256, 50, 50, false, 2, 1, 8, [], [], preferred: true),
            "selection cannot redirect self-only support");
        foreach (var guard in new uint[] { 3054, 3673 })
            check(!Allow(29093, 85, 45, false, 1, 1, 8, [], [guard], preferred: true) &&
                !Allow(29224, 85, 45, false, 1, 1, 8, [guard], [], preferred: true),
                $"selection respects Guard {guard} on the shield recipient or caster");
    }
}
