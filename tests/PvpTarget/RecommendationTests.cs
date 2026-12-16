using LocalToolkit;
using static LocalToolkit.PvpTargetPolicy;

internal static class RecommendationTests
{
    private sealed record Actor(ulong Id);

    internal static void Run(Action<bool, string> check)
    {
        var a = new Actor(1);
        var b = new Actor(2);
        var ally = new Actor(3);
        Actor? visible = null, temporary = null;
        var writes = 0;
        var natives = 0;
        bool stale = false, nested = false, fail = false, replace = false;
        uint result = 29402;
        PvpRecommendation<Actor>? recommendation = null;
        recommendation = new(() => temporary, value => { temporary = value; ++writes; },
            () => stale ? visible : temporary ?? visible, actor => actor.Id,
            button =>
            {
                check(button == SingleTarget && temporary != null, "ST button reads the temporary candidate");
                if (nested) check(recommendation!.For(b) == 0 && temporary == a, "no recursive override");
                if (fail) throw new InvalidOperationException("simulated error");
                if (replace) temporary = ally;
                return result;
            },
            id =>
            {
                ++natives;
                check(temporary != null && id < SingleTarget && id != 0, "only a real action is adjusted");
                return id == 29402 ? 41468u : id;
            });

        foreach (var current in new[] { null, a, b, ally })
        {
            visible = current;
            foreach (var target in new[] { a, b })
            {
                check(recommendation.For(target) == 41468, "MCH adjusted attack");
                check(visible == current && temporary == null, "empty, enemy or allied target retained");
            }
        }

        var before = writes;
        temporary = ally;
        check(recommendation.For(a, out var busy) == 0 && busy == PvpRecommendationIssue.Busy &&
            temporary == ally && writes == before, "existing override respected");
        temporary = null;
        check(recommendation.For(new(0)) == 0 && recommendation.For(new(0xE0000000)) == 0 && writes == before,
            "invalid IDs cannot be borrowed");
        stale = true;
        check(recommendation.For(a) == 0 && temporary == null, "inconsistent target aborts and clears");
        stale = false;
        visible = null;
        var calls = natives;
        foreach (var id in new uint[] { 0, SingleTarget, 1_000_004, uint.MaxValue })
        {
            result = id;
            check(recommendation.For(a, out var issue) == 0 && temporary == null && natives == calls &&
                issue == (id == 1_000_004 ? PvpRecommendationIssue.Paused : PvpRecommendationIssue.Unresolved),
                "paused or missing recommendation");
        }
        result = 29476;
        nested = true;
        check(recommendation.For(a) == result && temporary == null, "outer prediction after recursion");
        nested = false;
        fail = true;
        var thrown = false;
        try { recommendation.For(a); }
        catch (InvalidOperationException) { thrown = true; }
        check(thrown && temporary == null, "exception restores empty target");
        fail = false;
        check(recommendation.For(b) == result && temporary == null, "recovery after exception");
        recommendation.IsPve = id => id is 2866 or 16498;
        calls = natives;
        foreach (var id in new uint[] { 2866, 16498 })
        {
            result = id;
            check(recommendation.For(a, out var wrong) == 0 && wrong == PvpRecommendationIssue.PvePreset &&
                natives == calls && temporary == null, "PvE recommendation blocked before native transformation");
        }
        recommendation.IsPve = id => id == 41468; // simulate a mismatched result after a valid input
        result = 29402;
        check(recommendation.For(a, out var after) == 0 && after == PvpRecommendationIssue.PveAdjustment &&
            temporary == null, "second mode check rejects a bad native result");
        recommendation.IsPve = id => id is 2866 or 16498;
        result = 1_000_004;
        check(recommendation.For(a, out var pause) == 0 && pause == PvpRecommendationIssue.Paused &&
            temporary == null, "pause must not be a recoverable mode mismatch");
        result = 29405;
        check(recommendation.For(b) == result && temporary == null, "PvP drill remains distinct from PvE drill");
        replace = true;
        check(recommendation.For(a, out var changed) == 0 && changed == PvpRecommendationIssue.TargetChanged,
            "stale candidate must not supply a recommendation");
        check(temporary == ally && visible == null, "another plugin's new target is not erased");
        foreach (var step in new uint[] {29475, 29476, 29477, 41444, 41445, 41446, 29478})
            check(IsMonkStep(step), $"Monk route {step}");
        check(!IsMonkStep(29481) && !IsMonkStep(29484), "Monk utility does not trigger a combo correction");
    }
}
