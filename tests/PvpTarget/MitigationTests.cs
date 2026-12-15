using static LocalToolkit.PvpMitigation;

internal static class MitigationTests
{
    internal static void Run(Action<bool, string> check)
    {
        void Expect(double expected, uint action, uint[] target, string label, uint[]? self = null)
        {
            var actual = DamageTaken(action, target, self ?? []);
            check(Math.Abs(actual - expected) < 1e-9, $"{label}: expected {expected}, got {actual}");
        }

        Expect(1, 0, [], "no status or known attack");
        Expect(1, 29402, [0, 3026, 3087, 3118, 3158, 4116, 999999], "shields, field casters and unknowns");
        foreach (var immunity in new uint[] { 1301, 1302, 3039 })
        {
            check(IsInvulnerable([immunity]), $"protected from finishing hits {immunity}");
            Expect(0, 29405, [immunity, 3054, 4476], $"guard bypass cannot override {immunity}");
        }
        check(!IsInvulnerable([1300, 3054, 3673, 4096, 3119]), "guard, Cover caster and conditional field");
        Expect(0, 43251, [3119], "Sage field protects against outside hits");
        Expect(.5, 43251, [3119, 4096], "Pain allows damage without removing other mitigation", [3120]);
        Expect(0, 29405, [3119, 3120], "Pain must be on the attacker");
        Expect(.01, 0, [3054], "unresolved attacks respect current Guard");
        Expect(.505, 29402, [3673, 3054], "weakened Guard replaces full Guard");
        Expect(.505, 29402, [3673], "half of 99 percent reduction");
        foreach (var action in new uint[] { 29405, 43251, 29485, 43245, 29490, 29503, 29515, 29516,
            29537, 39174, 39178, 39182, 41477, 41488, 41489, 41490, 43248 })
        {
            Expect(1, action, [3054], $"attack {action} ignores Guard");
            Expect(.5, action, [3673, 4096], $"attack {action} still respects Snake Scales");
        }
        foreach (var action in new uint[] { 29402, 29406, 29407, 29408, 29415, 41468, 41469, 39173, 39183, 41430 })
            Expect(.01, action, [3054], $"ordinary attack {action} respects Guard");
        Expect(.67, 29402, [1240], "Chiten");
        Expect(.85, 29402, [3026, 3188], "Holy Sheltron shield and mitigation counted separately");
        Expect(.75, 29402, [3224], "Radiant Aegis mitigation independent of shield");
        Expect(.8 * .9 * 1.20, 29402, [3037, 3088, 3154], "independent reductions and vulnerability");
        Expect(1.10, 29402, [3113, 3113], "same vulnerability is not applied twice");
        Expect(1.05, 29402, [3053], "one Relentless Rush stack when count unavailable");
        Expect(1.15, 29402, [3177], "Life of the Dragon incoming vulnerability");
        Expect(1, 29402, [3179, 3202, 3242, 4306], "source-specific marks require owner information");
        Expect(.5 * 1.25, 29405, [3054, 1978, 4476], "Drill ignores Guard only");
    }
}
