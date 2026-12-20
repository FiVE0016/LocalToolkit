using LocalToolkit;
using static LocalToolkit.PvpAstrologianPolicy;
using Full = LocalToolkit.PvpFullRotation;

internal static class AstrologianTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(PvpTargetPolicy.BasicAttack(Job) == Malefic && Full.Placeholder(DoubleCast),
            "AST starts with Malefic, never the unresolved Double Cast button");
        foreach (var (button, action) in new[] { (DoubleCast, DoubleMalefic), (DoubleCast, DoubleBenefic),
            (DoubleCast, DoubleGravity), (Draw, Lady), (Draw, Lord), (Macrocosmos, Microcosmos),
            (41506u, 41507u), (29255u, Oracle) })
            check(Full.Parent(action) == button && Full.Parent(button) == button && !Full.Placeholder(action),
                $"AST rechecks the original button for {action}");
        check(Full.Parent(Benefic) == Benefic && Full.Parent(Gravity) == Gravity && Full.Parent(Malefic) == Malefic,
            "AST native spells remain distinct from their instant copies");

        Cards(check);
        check(KeepCharge(DoubleMalefic, 1, 0, false) && KeepCharge(DoubleMalefic, 1, 7.5f, false) &&
            !KeepCharge(DoubleMalefic, 1, 7.51f, false) && KeepCharge(DoubleMalefic, 1, 16, true),
            "AST reserve last copy for imminent Gravity or a wounded ally");
        check(!KeepCharge(DoubleMalefic, 0, 0, true) && !KeepCharge(DoubleMalefic, 2, 0, true) &&
            !KeepCharge(DoubleGravity, 1, 0, true) && !KeepCharge(DoubleBenefic, 1, 0, true) &&
            !KeepCharge(Malefic, 1, 0, true), "AST reserve does not block other spells or full charges");
        foreach (var seconds in new[] { -1f, float.NaN, float.PositiveInfinity })
            check(!KeepCharge(DoubleMalefic, 1, seconds, false), "AST invalid Gravity timer cannot reserve a copy");
        Party(check);
    }

    private static void Cards(Action<bool, string> check)
    {
        // Reproduce a valid Wrath draw that used to fall straight through to 29242.
        object enemy = new();
        object? temporary = null;
        uint suggested = Draw, adjusted = Draw;
        var wrath = new PvpRecommendation<object>(() => temporary, value => temporary = value, () => temporary,
            _ => 1UL, _ => suggested, id => id == Draw ? adjusted : id);
        Span<uint> order = stackalloc uint[5];
        foreach (var card in new[] { Draw, Lady, Lord })
        {
            adjusted = card;
            var resolved = wrath.For(enemy, out var issue);
            check(issue == PvpRecommendationIssue.None && temporary == null && resolved == card && Card(resolved),
                $"AST native card recommendation {card} restores the temporary target");
            foreach (var copy in new[] { DoubleGravity, DoubleMalefic })
            {
                var n = CardRoute(order, resolved, copy, true);
                check(order[..n].SequenceEqual([card, copy, Gravity, Macrocosmos, Malefic]),
                    $"AST card {card} first, offensive copy {copy} if unavailable, Malefic last");
            }
            foreach (var copy in new uint[] { 0, DoubleCast, DoubleBenefic, 1_000_004 })
            {
                var n = CardRoute(order, resolved, copy, true);
                check(order[..n].SequenceEqual([card, Gravity, Macrocosmos, Malefic]),
                    $"AST cooldown alternatives never route an unresolved or healing copy {copy} at an enemy");
            }
            var spells = CardRoute(order, resolved, DoubleGravity, false);
            check(order[..spells].SequenceEqual([Gravity, Macrocosmos, Malefic]),
                "AST disabled abilities skip both the card and its weave alternative");
        }
        foreach (var invalid in new uint[] { 0, PvpTargetPolicy.SingleTarget, 1_000_004 })
        {
            suggested = invalid;
            var resolved = wrath.For(enemy, out var issue);
            check(issue == (invalid == 1_000_004 ? PvpRecommendationIssue.Paused : PvpRecommendationIssue.Unresolved) &&
                temporary == null && resolved == 0 && CardRoute(order, resolved, DoubleGravity, true) == 0 &&
                CardRoute(order, invalid, DoubleMalefic, false) == 0, "AST no fallback from a pause or missing Wrath preset");
        }
        check(!Card(Malefic) && CardRoute(order, Gravity, DoubleGravity, true) == 0 &&
            CardRoute(order, Benefic, DoubleBenefic, true) == 0, "AST ordinary recommendations keep their own route");
        check(CardReady(Draw, Draw, []) && !CardReady(Draw, Draw, [4328]) && !CardReady(Draw, Draw, [4329]) &&
            !CardReady(Draw, Lord, []), "AST cannot redraw over a held card or stale button");
        foreach (var (card, buff, other) in new[] { (Lady, 4328u, 4329u), (Lord, 4329u, 4328u) })
            check(CardReady(card, card, [buff]) && !CardReady(card, card, []) && !CardReady(card, card, [other]) &&
                !CardReady(card, Draw, [buff]), $"AST card {card} needs both its proc and its live replacement");
        check(!CardReady(Oracle, Oracle, [4332]), "AST unrelated proc is not a card");
    }

    private static void Party(Action<bool, string> check)
    {
        var group = new Group { Enemies20 = 1 };
        foreach (var distance in new[] { -1f, float.NaN, float.PositiveInfinity, 30.01f })
            group.Observe(1, distance, 2);
        foreach (var hp in new[] { -1, 0, 101, 71 }) group.Observe(hp, 0, 2);
        check(!group.NeedsHealing && !group.Critical20 && !group.Release && group.Hurt15 == 0 && group.Hurt20 == 0,
            "AST ignores dead, invalid, healthy and distant observations");
        group.Observe(66, 15, 0);
        group.Observe(70, 20, 0);
        check(group.Hurt15 == 1 && group.Hurt20 == 2 && !group.NeedsHealing && !group.Release,
            "AST counts the 15y and 20y circles independently of the healing reserve");
        group.Observe(65, 30, 0);
        group.Observe(1, 20.01f, 2);
        check(group.NeedsHealing && group.Hurt20 == 2 && !group.Critical20 && !group.Release,
            "AST 30y reserve never inflates group coverage or releases a distant Macrocosmos");

        var critical = new Group();
        critical.Observe(Critical, 15.01f, 0);
        check(!BeforeLimit(Priority(43256, 100, true, critical)) &&
            !BeforeLimit(Priority(DoubleBenefic, Critical + 1, false, critical)),
            "AST no out-of-range Stoneskin and no ordinary single heal ahead of the limit");
        foreach (var remaining in new[] { 0, -1f, 10.01f, float.NaN, float.PositiveInfinity })
            critical.Observe(Critical, 15, remaining);
        check(critical.Critical20 && !critical.Release, "AST critical ally needs our own active Macrocosmos");
        critical.Observe(Critical, 15, 10);
        check(critical.Release, "AST critical recipient can trigger immediate Microcosmos");
        var stored = new Group();
        stored.Observe(Critical + 1, 20, 7.51f);
        stored.Observe(65, 20, 7.5f);
        stored.Observe(60, 20, 0);
        check(!stored.Critical20 && !stored.Release, "AST fresh and unmarked allies do not count as stored damage");
        stored.Observe(70, 20, 7.5f);
        check(stored.Release, "AST two wounded recipients after 2.5 seconds");
        var single = new Group();
        single.Observe(50, 20, 7.5f);
        check(single.Release, "AST single half-health recipient after 2.5 seconds");

        var copy = Priority(DoubleBenefic, Critical, false, critical);
        var heal = Priority(43255, Critical, false, critical);
        var baseHeal = Priority(Benefic, Critical, false, critical);
        var burst = Priority(Microcosmos, 100, true, critical);
        var card = Priority(Lady, 100, true, critical);
        var shield = Priority(43256, 100, true, critical);
        check(copy < heal && heal < baseHeal && baseHeal < burst && burst < card && card < shield &&
            BeforeLimit(shield), "AST critical party heals, then emergency group actions before LB");
        check(Priority(Benefic, Critical, true, critical) < Priority(43255, Critical, true, critical) &&
            Priority(Benefic, 49, false, group) < Priority(DoubleBenefic, 50, false, group),
            "AST reduced self-heal loses ties and lower HP beats spell preference");
        check(Priority(Lady, 100, true, group) < Priority(Lady, 100, true, default) &&
            !BeforeLimit(Priority(Microcosmos, 100, true, group)) && !BeforeLimit(Priority(Lady, 100, true, group)) &&
            !BeforeLimit(Priority(Benefic, 60, false, group)) && !BeforeLimit(Priority(Malefic, 1, false, group)),
            "AST noncritical support and unrecognised actions do not interrupt LB");
    }
}
