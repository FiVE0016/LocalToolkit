namespace LocalToolkit;

// CN PvP targetable support actions, in priority order. IDs are the resolved
// skills. The caller checks the equipped role slot, adjusted button, cost,
// target flags, recast, range and line of sight before using any candidate.
internal static class PvpHealerSupport
{
    internal static ReadOnlySpan<uint> Actions(uint job) => job switch
    {
        19 => [29066],                                       // PLD Guardian
        20 => [29484],                                       // MNK Thunderclap
        23 => [29400, 43250],                                // BRD
        24 => [29227, 29225, 43256, 29224, 43255],           // WHM
        25 => [29660],                                       // BLM
        27 => [29670],                                       // SMN
        28 => [41501, 29234, 43256, 29232, 43255, 29236],    // SCH
        30 => [29508],                                       // NIN Meisui
        31 => [43250],                                       // MCH
        32 => [29093],                                       // DRK
        33 => [29254, 41504, 29247, 43256, 29243, 43255],    // AST
        35 => [41496, 41494],                                // RDM
        37 => [41443],                                       // GNB
        38 => [29429, 29431, 43250],                         // DNC
        39 => [29552],                                       // RPR Arcane Crest
        40 => [43256, 43255, 29264, 29261],                  // SGE
        41 => [39184],                                       // VPR
        42 => [39212, 39211],                                // PCT
        _ => [],
    };

    // Keep the original urgency for AST's limit timing. Selection breaks the
    // tie between recipients before comparing ordinary healing scores.
    internal static bool BetterRecipient(ulong preferred, ulong candidate, int rank, ulong best, int bestRank) =>
        best == 0 || (preferred != 0 && (candidate == preferred) != (best == preferred)
            ? candidate == preferred : rank < bestRank);

    internal static bool Allow(uint id, int hp, int allyHp, bool isSelf, int hurtAllies, int enemies,
        float distance, ReadOnlySpan<uint> self, ReadOnlySpan<uint> ally, PvpAstrologianPolicy.Group group = default,
        bool preferred = false, int offset = 0)
    {
        if (hp is < 1 or > 100 || allyHp is < 1 or > 100 || hurtAllies < 0 || enemies < 0 ||
            !float.IsFinite(distance) || distance < 0 || distance > PvpRadarRange.Search(30, offset) || Disabled(self)) return false;

        var target = isSelf ? self : ally;
        var health = isSelf ? hp : allyHp;
        var threat = enemies > 0;
        var bound = self.Contains(1345u);
        var protectedTarget = target.Contains(1301u) || target.Contains(1302u) ||
            target.Contains(3039u) || target.Contains(3054u) || target.Contains(3673u);
        var needsShield = !protectedTarget && (health <= 55 || threat && health <= 80);
        var groupDanger = hurtAllies >= 2 || enemies >= 3;

        return id switch
        {
            // Guardian's sheet range is 20y but the CN effect requires a 10y tether.
            29066 => !isSelf && distance <= Math.Min(10, PvpRadarRange.Search(20, offset)) && !bound && !self.Contains(1300u) &&
                !protectedTarget && health <= 45 && (hp >= 65 || self.Contains(1302u)) &&
                (threat || health <= 25),
            29484 => !isSelf && distance <= PvpRadarRange.Search(20, offset) && !bound && !target.Contains(3173u) &&
                (hp >= 60 && health <= 50 && !protectedTarget || Retreat(hp, health, distance, enemies)),
            29660 or 29261 or 39184 => !isSelf && !bound && distance <= PvpRadarRange.Search(id == 39184 ? 20 : 25, offset) &&
                Retreat(hp, health, distance, enemies),

            // Ward or cleanse one of the six effects listed by CN Purify.
            29400 => !target.Contains(3143u) && !target.Contains(2178u) && !target.Contains(3248u) &&
                (Cleansable(target) || threat && !protectedTarget && health <= 70),
            29227 => !target.Contains(3086u) && (Cleansable(target) || needsShield),
            29508 => self.Contains(1317u) && !target.Contains(3189u) &&
                (Cleansable(target) || health <= 55),

            // WHM Cure III replaces Cure II. A prepared button cannot cast its base.
            29225 => self.Contains(3083u) && (health <= 70 || hurtAllies >= 2 && health <= 85),
            29224 => !self.Contains(3083u) && health <= 75,

            // Spread an existing Galvanize, not a bare healing target. Seraph's
            // own actions are pet effects and must never be requested by the player.
            29234 => target.Contains(3087u) && groupDanger && (isSelf || preferred || !self.Contains(3087u)),
            29232 => !target.Contains(3087u) && (health <= 75 || needsShield),
            29236 => isSelf && threat && !self.Contains(3093u),
            41501 => isSelf && self.Contains(4327u) && !self.Contains(3098u) &&
                (groupDanger || hurtAllies > 0 || hp <= 75),

            // AST Double Cast becomes 29247 only after Aspected Benefic.
            29247 => health <= 65 && !target.Contains(3100u),
            29243 => health <= 75 && (!target.Contains(3099u) || health <= 35),
            29254 => isSelf && self.Contains(3104u) && group.Release,
            41504 => isSelf && self.Contains(4328u) && (enemies >= 2 || hurtAllies > 0 || hp <= 85),

            29670 => needsShield && !target.Contains(3224u),
            29093 => needsShield && !target.Contains(1308u),
            41443 => needsShield && !target.Contains(4295u) && !target.Contains(4296u),
            41496 => isSelf && needsShield && !self.Contains(4320u),
            41494 => isSelf && threat && !self.Contains(2282u) && !self.Contains(4322u),
            29552 => isSelf && needsShield && !self.Contains(2861u),
            39211 => isSelf && (needsShield || threat && groupDanger) &&
                !self.Contains(4114u) && !self.Contains(4115u),
            39212 => isSelf && self.Contains(4114u) && hp > 40 && groupDanger,

            // Persistent links must not follow the lowest HP target each tick.
            29431 => !isSelf && health >= 50 && !self.Contains(2026u) && !target.Contains(2027u),
            29264 => !self.Contains(2871u) && !target.Contains(2872u),
            29429 => isSelf && (hp <= 75 || hurtAllies >= 2),

            // Role actions are alternatives. The healer spell costs 2,000 MP
            // and restores only half its usual amount when targeting the caster.
            43250 => threat && !target.Contains(4479u) && health >= 35,
            43255 => health <= (isSelf ? 35 : 55),
            43256 => isSelf && !self.Contains(4481u) && (groupDanger || hp <= 60),
            _ => false,
        };
    }

    private static bool Retreat(int hp, int allyHp, float distance, int enemies) =>
        enemies > 0 && hp <= 35 && allyHp >= 65 && distance >= 8;

    private static bool Cleansable(ReadOnlySpan<uint> statuses)
    {
        foreach (var status in statuses)
            if (status is 1343 or 1344 or 1345 or 1347 or 3219 or 3085) return true;
        return false;
    }

    private static bool Disabled(ReadOnlySpan<uint> statuses)
    {
        foreach (var status in statuses)
            if (status is 1343 or 1347 or 1348 or 3023 or 3024 or 3054 or 3085 or 3219 or 3673)
                return true;
        return false;
    }
}
