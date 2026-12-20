namespace LocalToolkit;

// A lethal hit only authorizes that exact action on this target. Never lift
// the restriction for an entire combo or predict another player's damage.
internal static class PvpGuardPolicy
{
    internal static bool RemovesGuard(uint action) => action is
        29083 or 29485 or 43245 or // Primal Scream, Meteodrive, Full Swing
        29432 or 29553;            // Contradance (Seduced), Tenebrae Lemurum (Hysteria)

    internal static bool Guarded(ReadOnlySpan<uint> effects) =>
        effects.Contains(3054u) || effects.Contains(3673u);

    internal static bool Skip(bool enabled, uint action, uint hp, uint max, int shield,
        ReadOnlySpan<uint> effects, ReadOnlySpan<uint> self, uint zone, bool ownMark = false)
    {
        if (!enabled || !Guarded(effects) || RemovesGuard(action)) return false;
        if (hp == 0 || max == 0 || hp > max || effects.Contains(1420u)) return true;
        var taken = PvpMitigation.DamageTaken(action, effects, self);
        if (!(taken > 0)) return true;
        // Explicit defeat conditions compare raw HP, unlike regular damage.
        if (action is 29515 or 29516 && (ulong)hp * 2 < max ||
            action == 41458 && (ulong)hp * 4 < max) return false;
        var effective = PvpTargetPolicy.EffectiveHp(hp, max, shield, taken);
        // Zantetsuken with our own Kuzushi deals maximum HP damage, not instant defeat.
        if (action == 29537 && ownMark && effects.Contains(3202u))
            return effective > max || hp + max * (Math.Max(0, shield) / 100.0) > max;
        return effective > PvpExecution.GuardEstimate(action, hp, max, self, zone);
    }

    // These offensive actions use a ground point or the caster's own ID. They
    // still need an eligible enemy. Do not require one for heals or party buffs.
    internal static bool NeedsEnemy(uint action, int hp = 100, int hurtAllies = 0) => action switch
    {
        // Preserve these buttons for their independent healing or protection triggers.
        29483 => hp > 65, // Earth's Reply
        29255 or 39215 => hurtAllies < 2,
        29266 => hurtAllies < 2 && hp > 50,
        29267 => hurtAllies < 2 && hp > 60,
        _ => action is
            29080 or 29094 or 29095 or 29097 or 29130 or 29253 or
            29412 or 29422 or >= 29423 and <= 29427 or 29469 or 29470 or 29481 or
            29496 or 29497 or 29499 or 29513 or 29514 or 29526 or 29527 or 29528 or
            29657 or 29673 or 29736 or 39186 or 41433 or 41438 or 41442 or 41470 or
            41457 or 41505 or 41511 or 43243 or 43252,
    };
}
