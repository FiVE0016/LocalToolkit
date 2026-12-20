namespace LocalToolkit;

internal static class PvpAstrologianPolicy
{
    internal const uint Job = 33, Malefic = 29242, Benefic = 29243, Gravity = 29244, DoubleCast = 29245,
        DoubleMalefic = 29246, DoubleBenefic = 29247, DoubleGravity = 29248, Macrocosmos = 29253,
        Microcosmos = 29254, Draw = 41503, Lady = 41504, Lord = 41505, Oracle = 41508;
    internal const int Critical = 35;

    // Only after a valid Wrath recommendation. A paused or missing preset never
    // starts a rotation. Cards are self casts, including the damaging Lord.
    internal static bool Card(uint id) => id is Draw or Lady or Lord;

    internal static int CardRoute(Span<uint> actions, uint recommendation, uint copy, bool abilities)
    {
        if (!Card(recommendation)) return 0;
        var count = 0;
        if (abilities) actions[count++] = recommendation;
        if (abilities && copy is DoubleGravity or DoubleMalefic) actions[count++] = copy;
        actions[count++] = Gravity;
        actions[count++] = Macrocosmos;
        actions[count++] = Malefic;
        return count;
    }

    internal static bool CardReady(uint id, uint adjusted, ReadOnlySpan<uint> self) =>
        adjusted == id && id switch
        {
            Draw => !self.Contains(4328u) && !self.Contains(4329u),
            Lady => self.Contains(4328u),
            Lord => self.Contains(4329u),
            _ => false,
        };

    internal static bool KeepCharge(uint action, uint charges, float gravity, bool needsHealing) =>
        action == DoubleMalefic && charges == 1 && (needsHealing || gravity is >= 0 and <= 7.5f);

    // Party ranges are centred on the caster. The single-target heal has its
    // own 30y reach and still goes through the game's range and sight checks.
    internal struct Group
    {
        internal int Hurt15, Hurt20, Enemies20;
        internal bool Critical15, Critical20, NeedsHealing, Release;
        private int stored;

        internal void Observe(int hp, float distance, float ownMacro)
        {
            if (hp is < 1 or > 100 || !float.IsFinite(distance) || distance < 0) return;
            if (hp <= 65 && distance <= 30) NeedsHealing = true;
            if (hp > 70 || distance > 20) return;
            ++Hurt20;
            if (distance <= 15) ++Hurt15;
            if (hp <= Critical)
            {
                Critical20 = true;
                if (distance <= 15) Critical15 = true;
            }
            // The effect lasts 10s and heals on expiry. Let it store damage
            // for at least 2.5s unless one of our own recipients is critical.
            if (ownMacro is not (> 0 and <= 10)) return;
            if (hp <= Critical) Release = true;
            if (ownMacro <= 7.5f && (++stored >= 2 || hp <= 50)) Release = true;
        }
    }

    // Lower wins. Compare HP across spells before breaking ties by action.
    // Critical single-target heals precede group cooldowns and Divination.
    private static int Single(int hp) => hp * 4 + (hp > Critical ? 3 : 0);
    internal static int Priority(uint id, int hp, bool mine, Group group) => id switch
    {
        DoubleBenefic => Single(hp),
        43255 when !mine && hp <= Critical => Single(hp) + 1,
        Benefic => Single(hp) + 2,
        43255 => Single(hp) + 3,
        Microcosmos => group.Critical20 ? 144 : 201,
        Lady => group.Critical20 ? 145 : group.Hurt20 >= 2 ? 202 : 270,
        43256 => group.Critical15 ? 146 : 265,
        _ => int.MaxValue,
    };

    internal static bool BeforeLimit(int priority) => priority <= 146;
}
