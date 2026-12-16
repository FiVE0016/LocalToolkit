namespace LocalToolkit;

internal static class PvpTacticalPolicy
{
    // The same teammate can be present in both feeds. Never add the counts.
    internal static int Votes(int original, int observed) => observed >= 2
        ? Math.Max(original, observed) : original;

    internal static bool PauseEngage(bool withdrawing, bool moves, bool escape, bool pull) =>
        withdrawing && (pull || moves && !escape);

    internal static bool Opportunity(bool exposed, int focus, int hp, bool guarded) =>
        hp is > 0 and <= 100 && !guarded && (focus >= 2 || exposed && hp <= 70);

    // The normal job rules still run. Do not open an encounter with a self-sacrifice,
    // ground, support or movement LB just because a distant enemy is under pressure.
    internal static bool OpeningLimit(uint id) => id is 29230 or 41498;

    internal static int LimitPriority(uint id, bool ownMark, bool guard, int hp) => id switch
    {
        29537 when ownMark => 3,
        29515 or 29516 when hp is > 0 and < 50 => 3,
        29485 when guard => 2,
        _ => 0,
    };

    // Sort known direct hits stably within their existing positions. The caller
    // still handles transformed skills, GCDs, weaves and basic combos in order.
    internal static void OrderBurst(Span<uint> actions, ReadOnlySpan<uint> self, uint zone)
    {
        for (var i = 1; i < actions.Length; i++)
        {
            var value = Estimate(actions[i], self, zone);
            if (value <= 0) continue;
            var current = i;
            for (var j = i - 1; j >= 0; --j)
            {
                var other = Estimate(actions[j], self, zone);
                if (other == 0) continue;
                if (other >= value) break;
                (actions[j], actions[current]) = (actions[current], actions[j]);
                current = j;
            }
        }
    }

    private static int Estimate(uint id, ReadOnlySpan<uint> self, uint zone) =>
        PvpExecution.Estimate(id, self, zone);
}
