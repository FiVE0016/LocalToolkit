namespace LocalToolkit;

// Relative damage for ranking PvP targets. CN Status identifies the recipient,
// ActionTransient supplies the percentages (action IDs in the comments).
internal static class PvpMitigation
{
    // Exclude redirected damage (Guardian, 29066) and the 1 HP floor (29097)
    // from finishing targets as well as Hallowed Ground (29069).
    internal static bool IsInvulnerable(ReadOnlySpan<uint> targetStatuses) =>
        targetStatuses.Contains(1301u) || targetStatuses.Contains(1302u) || targetStatuses.Contains(3039u);

    internal static double DamageTaken(uint actionId, ReadOnlySpan<uint> targetStatuses, ReadOnlySpan<uint> selfStatuses)
    {
        // 3118 is the Sage's field. 3119 protects a recipient only against
        // attackers without the field's DoT (29266 / 29267).
        if (IsInvulnerable(targetStatuses) ||
            (targetStatuses.Contains(3119u) && !selfStatuses.Contains(3120u))) return 0;

        double multiplier = 1;
        if (!BypassesGuard(actionId))
        {
            // Guard (29054 / 29735) reduces damage by 99%. Chain Stratagem
            // (29716) and Shield Smite (41430) halve this reduction instead
            // of applying their usual vulnerability. Count only one Guard.
            if (targetStatuses.Contains(3673u)) multiplier = .505;
            else if (targetStatuses.Contains(3054u)) multiplier = .01;
        }

        // Estimate independent effects multiplicatively. No source or stack
        // metadata here: ignore attacker-specific marks and count each ID once.
        // HP barriers are accounted for by the caller.
        for (var i = 0; i < targetStatuses.Length; i++)
        {
            var status = targetStatuses[i];
            var factor = status switch
            {
                1978 or 4096 or 4320 => .50,  // 43244, 39185, 41496
                1240 or 3210 => .67,          // 29533, 29069
                2178 or 3052 or 3162 or 3224 or 4117 or 4479 => .75, // 29400, 29130, 29422, 29670, 39215, 43250
                2052 or 3037 or 4316 => .80,  // 29428, 29094, 41478
                3188 or 4304 or 5531 => .85,  // 29067, 29514, 29671
                1415 or 1452 or 3088 or 4295 => .90, // 29229, 41504, 29232, 41443
                2282 => .92,                  // 41494
                3053 => 1.05,                 // 29130, one confirmed stack
                1406 or 1451 or 3029 or 3113 or 4111 or 4283 or 4303 => 1.10, // 29716, 41505, 29079, 29262/3, 39207, 41430, 41451
                3177 => 1.15,                 // 29491
                3085 or 3154 => 1.20,         // 29228, 29408 with Analysis
                1986 or 4476 => 1.25,         // 43291, 43243
                _ => 1.0,
            };
            if (factor != 1 && !targetStatuses[..i].Contains(status)) multiplier *= factor;
        }
        return multiplier;
    }

    // Do not make 99% mitigation a priority over other vulnerable targets.
    internal static bool CanFocus(uint actionId, ReadOnlySpan<uint> target) =>
        !target.Contains(3054u) || target.Contains(3673u) || BypassesGuard(actionId);

    // Only resolved actions whose own damage ignores Guard (CN ActionTransient).
    // Neither a separate proc nor a Guard removal makes the parent skill pierce.
    internal static bool PiercesGuard(uint actionId) => actionId is
        29405 or 29490 or 29503 or 29515 or 29516 or 29537 or
        >= 39174 and <= 39182 or >= 41488 and <= 41490 or
        43248 or 43251;

    // Damage calculation also includes Meteodrive, Full Swing and the
    // separate Wreath of Fire damage effect. Keep their existing scheduling.
    internal static bool BypassesGuard(uint actionId) =>
        PiercesGuard(actionId) || actionId is 29485 or 43245 or 41477;
}
