using System.Numerics;
using LocalToolkit;
using static LocalToolkit.PvpMachinistPolicy;

internal static class MachinistTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(FullMode(true, 31, true) && !FullMode(false, 31, true) && !FullMode(true, 31, false),
            "Machinist mode requires both switches");
        foreach (var job in new uint[] { 0, 23, 38, 42 })
            check(!FullMode(true, job, true), $"Machinist mode excludes job {job}");

        foreach (var key in new uint[] { PvpTargetPolicy.SingleTarget, Basic, Blazing, Drill, FullMetal })
            check(DeferInput(Job, key, false, 0, 0xE0000000) && DeferInput(Job, key, false, 5, 5)
                && !DeferInput(Job, key, true, 5, 5) && !DeferInput(Job, key, false, 5, 7)
                && !DeferInput(20, key, false, 5, 5), $"defer only MCH attack repeats {key}");
        foreach (var key in new uint[] { Turret, Scatter, Spite, 29054, 1_000_004, 1_000_001 })
            check(!DeferInput(Job, key, false, 0, 0), $"keep manual priority {key}");
        check(TurretWindow(0) && TurretWindow(.75f) && !TurretWindow(.5f) && !TurretWindow(float.NaN),
            "a distant turret can open outside rifle range without clipping a pending GCD");
        check(AlternateProbe(565, Basic) == FullMetal && AlternateProbe(565, Blazing) == Blazing &&
            AlternateProbe(0, Blazing) == Blazing && AlternateProbe(562, Basic) == 0 &&
            AlternateProbe(566, Basic) == 0 && AlternateProbe(565, 1_000_004) == 0,
            "directional range probe, transformed action and pause boundaries");
        PvpTargetPolicy.Rank Opponent(uint skill, bool guard) => new(
            PvpTargetPolicy.EffectiveHp(guard ? 10000u : 20000u, 60000, 0,
                PvpMitigation.DamageTaken(skill, guard ? [3054u] : [], [])), false, 15, guard ? 2u : 1u);
        var a = Opponent(Basic, false);
        var b = Opponent(Drill, true);
        check(a.BetterThan(Opponent(Basic, true), false) && b.BetterThan(Opponent(Drill, false), false)
            && RestoreFirst(Job, a.Id, Drill, b.Id, a.Id), "Basic A -> Drill B -> Basic A retries Drill on A");
        check(!RestoreFirst(Job, a.Id, Drill, b.Id, 3) && !RestoreFirst(Job, a.Id, Spite, b.Id, a.Id)
            && !RestoreFirst(Job, a.Id, Scatter, b.Id, a.Id) && !RestoreFirst(20, a.Id, Drill, b.Id, a.Id),
            "no unverified third enemy or reserved action after reranking");

        foreach (var id in new uint[]
            { 29402, 29404, 29405, 29406, 29407, 29408, 29409, 29412, 29414, 29415, 41468, 41469, 41470 })
            check(PlayerSkill(id), $"Machinist action {id} including transformed buttons");
        foreach (var id in new uint[] { 0, 29403, 29410, 29411, 29413, 29416, 29054, 43251, uint.MaxValue })
            check(!PlayerSkill(id), $"reject obsolete, effect, turret and unrelated actions {id}");

        check(Tool([]) == 0 && Tool([3148, 3149, 3154, 3155, 3158]) == 0, "no tool without ready status");
        foreach (var (ready, skill) in new[] { (3150u, 29405u), (3151u, 29406u), (3152u, 29407u), (3153u, 29408u) })
            check(Tool([3158, ready, 3149]) == skill, $"resolve Machinist tool from {ready}");
        check(Tool([3153, 3152, 3151, 3150]) == 29405, "overlapping tool statuses resolve in chain order");

        check(CanFinish(1) && CanFinish(40000) && !CanFinish(40001), "Marksman's Spite effective HP threshold");
        double Effective(uint hp, int shield, params uint[] statuses) =>
            PvpTargetPolicy.EffectiveHp(hp, 60000, shield, PvpMitigation.DamageTaken(Spite, statuses, []));
        check(CanFinish(Effective(34000, 10)) && !CanFinish(Effective(34001, 10)), "Spite counts barriers");
        check(!CanFinish(Effective(10000, 0, 3054)) && !CanFinish(Effective(1, 0, 1302)),
            "Guard and invulnerability block otherwise lethal Spite");
        check(CanFinish(Effective(45000, 0, 3154)), "analyzed Chain Saw vulnerability can enable Spite");
        foreach (var hp in new[] { -1d, 0, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            check(!CanFinish(hp), $"invalid effective HP {hp}");

        check(ShouldDetonate(0.01f) && ShouldDetonate(1.4f), "Detonate just before Wildfire expires");
        foreach (var seconds in new[] { -1f, 0f, 1.401f, 8f, float.NaN, float.PositiveInfinity })
            check(!ShouldDetonate(seconds), $"no early or expired Detonate at {seconds}");

        var origin = new Vector3(30, -3, 40);
        check(TurretReach(origin, origin) && TurretReach(origin, origin + new Vector3(15, 0, 20)),
            "turret uses a relative ground position up to 25 metres");
        check(!TurretReach(origin, origin + new Vector3(15, 1, 20)) &&
            !TurretReach(origin, origin + new Vector3(25.01f, 0, 0)), "turret range includes elevation");
        check(!TurretReach(origin, new Vector3(float.NaN)) && !TurretReach(new Vector3(float.PositiveInfinity), origin),
            "turret rejects invalid coordinates");
    }
}
