using LocalToolkit;
using static LocalToolkit.PvpScatterPolicy;

internal static class ScatterRangeTests
{
    internal static void Run(Action<bool, string> check)
    {
        static Enemy At(ulong id, float edge, double hp) =>
            new(id, new(edge + 1, 0), .5f, edge, hp, 0, false, false);

        var shorter = PvpRadarRange.Search(PvpScatterPolicy.Range, -4);
        var primary = At(1, 8, 20000);
        var other = At(2, 12, 50000);
        check(Evaluate(primary, [primary], null, false, shorter) == Reason.Finish &&
            Evaluate(At(1, 8.01f, 20000), [], null, false, shorter) == Reason.None,
            "Scattergun respects the reduced primary search boundary");
        check(InScanRange(other.Edge, shorter) && !InScanRange(12.01f, shorter) &&
            Evaluate(primary, [primary, other], null, false, shorter) == Reason.None,
            "a second enemy in the native cone still prevents double damage");
        var lethal = primary with { Hp = 10000 };
        check(Evaluate(lethal, [lethal, other], null, false, shorter) == Reason.Finish &&
            Evaluate(lethal, [lethal, other], new(20, 0), false, shorter) == Reason.None &&
            Evaluate(lethal, [lethal, other with { Focus = 1 }], null, false, shorter) == Reason.None,
            "the shorter search preserves collateral crystal and ally focus checks");

        var longer = PvpRadarRange.Search(PvpScatterPolicy.Range, 4);
        var distant = At(3, 16, 10000);
        check(InScanRange(distant.Edge, longer) && !InScanRange(16.01f, longer) &&
            Evaluate(distant, [distant], null, false) == Reason.None &&
            Evaluate(distant, [distant], null, false, longer) == Reason.Finish,
            "only an expanded search considers a distant Scattergun candidate");
        check(Evaluate(primary, [primary, distant], null, false, longer) == Reason.Finish,
            "an expanded search keeps the native cone for collateral hits");
        check(!CanAim(566, 0, false, out _) && !CanAim(0, 566, false, out _) &&
            !PvpAbilityPolicy.MayFace(565, true, distant.Edge, PvpScatterPolicy.Range, -1),
            "a wider search cannot bypass native range checks or turn outside the cone's reach");
        foreach (var edge in new[] { -1, float.NaN, float.PositiveInfinity })
            check(!InScanRange(edge, longer) && Evaluate(At(1, edge, 1), [], null, false, longer) == Reason.None,
                "Scattergun ignores invalid search distances");
    }
}
