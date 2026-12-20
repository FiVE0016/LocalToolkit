namespace LocalToolkit;

// CN Action / ActionTransient and PvPActionSort. The caller validates the job,
// live replacement, cooldown, actual target, reach, line of sight and gauge.
// Dedicated PLD, WAR, SMN and MCH policies retain their own scheduling.
internal static class PvpAllLimits
{
    internal static ReadOnlySpan<uint> Actions(uint job) => job switch
    {
        20 => [29485],                                          // MNK Meteor Drive
        22 => [29499, 29497],                                   // DRG Sky Shatter before Sky High
        23 => [41467, 29401],                                   // BRD Encore
        24 => [29230],                                          // WHM Afflatus Purgation
        25 => [41480, 41481, 29662, 29651, 29655],              // BLM stars, resonance, Flare/Freeze
        28 => [41501, 41502, 41500],                            // SCH Consolation before the damage filler
        30 => [29516, 29515],                                   // NIN spend the chain first
        32 => [41437, 29097, 41436, 41435, 41434],              // DRK Eventide and the Blackblood combo
        33 => [41508, 29255],                                   // AST Oracle
        34 => [29537],                                          // SAM Zantetsuken
        35 => [41498],                                          // RDM Southern Cross
        37 => [29469, 29130],                                   // GNB Terminal Trigger
        38 => [29432],                                          // DNC Contradance
        39 => [41458, 29554, 29548, 29544, 29543, 29553],       // RPR Perfectio, Communio, Enshroud
        40 => [29267, 29266],                                   // SGE relocation before first placement
        41 => [39179, 39180, 39181, 39182, 39169, 39170, 39171, 39172, 39173, 39190],
        42 => [39216, 39215],                                   // PCT Star Prism
        _ => [],
    };

    // Cost type 14 consumes the bar. Category 15 also includes free follow-ups
    // and server-side effects (29498, 29131) that the player must never submit.
    internal static bool IsLimit(uint id) => id is
        29069 or 29083 or 29097 or 29130 or 29230 or 29255 or 29266 or 29401 or
        29415 or 29432 or 29485 or 29497 or 29515 or 29537 or 29553 or 29662 or
        29673 or 29678 or 39190 or 39215 or 41498 or 41502;

    // Only the three early-ending actions need timing data. Give Communio room
    // for its cast. Let Relentless Rush tick before using the optional stun.
    internal static bool Finish(uint id, int stacks, float remaining)
    {
        if (id is not (29554 or 39173 or 29469)) return true;
        if (!float.IsFinite(remaining) || remaining <= 0 || stacks < 0) return false;
        return id switch
        {
            29554 => stacks == 1 || remaining <= 3f,       // Enshrouded (2863)
            // Reawakened (4094) is not a stack counter. Check every available
            // Legacy and Generation above before falling back to Ouroboros.
            39173 => true,
            _ => remaining <= 0.8f,                        // Relentless Rush (3052)
        };
    }

    internal static bool Allow(uint id, int hp, int targetHp, int enemies, int hurtAllies,
        float distance, ReadOnlySpan<uint> self, ReadOnlySpan<uint> target, bool lethalGuard = false, int offset = 0)
    {
        if (hp is <= 0 or > 100 || enemies < 0 || hurtAllies < 0 || float.IsNaN(distance) || distance < 0 ||
            self.Contains(3054u) || self.Contains(3673u) || self.Contains(1343u) || self.Contains(1347u) ||
            self.Contains(3024u) || self.Contains(3085u) || self.Contains(3219u)) return false;

        // Self and ground effects have no hostile target. 'enemies' counts
        // players within 15y, so longer ranged attacks can have zero here.
        switch (id)
        {
            case 29497: return !self.Contains(3180u) && distance <= 10;
            case 29499: return self.Contains(3180u) && distance <= 5;
            case 29401: return !self.Contains(3144u) && !self.Contains(4312u) && distance <= 25;
            case 29662: return !self.Contains(3222u) && !self.Contains(4317u) && distance <= 25;
            case 41502: return !self.Contains(4327u) && (hurtAllies >= 2 || hp <= 60 || enemies >= 2);
            case 41501: return self.Contains(4327u) && (hurtAllies > 0 || enemies > 0);
            // Eventide drops the user to 1 HP. Stay in reach of its healing follow-up.
            case 29097: return !self.Contains(3039u) && !self.Contains(4290u) && distance <= 10 &&
                               (hp <= 50 || enemies >= 2 || distance <= 5);
            case 29255: return !self.Contains(4332u) && !self.Contains(3105u) && distance <= 15 &&
                               (enemies >= 2 || hurtAllies > 0);
            case 29130: return !self.Contains(3052u) && distance <= 6;
            case 29469: return self.Contains(3052u) && distance <= 6;
            case 29432: return distance <= 15 && (enemies >= 2 || distance <= 5 || hp <= 50);
            case 29553: return !self.Contains(2863u) && !self.Contains(4309u) && distance <= 10;
            case 29266: return !self.Contains(3118u) && !self.Contains(3119u) &&
                               (hurtAllies >= 2 || hp <= 50 || enemies >= 2);
            case 29267: return self.Contains(3118u) && !self.Contains(3119u) && (hp <= 60 || hurtAllies >= 2);
            case 39215: return !self.Contains(4118u) && (distance <= 8 || hurtAllies >= 2);
            // Southern Cross can also centre on an ally or self.
            case 41498 when hurtAllies >= 2 || hp <= 45: return true;
        }

        if (targetHp is <= 0 or > 100 || !float.IsFinite(distance) ||
            PvpMitigation.IsInvulnerable(target) || target.Contains(3119u) && !self.Contains(3120u)) return false;
        var guard = target.Contains(3054u) || target.Contains(3673u);
        var mobile = !self.Contains(1345u);
        // Only the directed skill's maximum is adjustable. Tactical proximity
        // tests and the physical footprint of self effects stay unchanged.
        bool InReach(int range) => distance <= PvpRadarRange.Search(range, offset);
        return id switch
        {
            29485 => mobile && InReach(20) && (guard || targetHp <= 40),
            41467 => self.Contains(4312u) && InReach(25),
            29230 => InReach(40) && (!guard || lethalGuard) && (targetHp <= 50 || enemies >= 2 || hurtAllies > 0 || distance <= 15),
            41480 => InReach(25) && self.Contains(4317u) && Fire(self),
            41481 => InReach(25) && self.Contains(4317u) && Ice(self),
            29651 => InReach(25) && self.Contains(3222u) && !Ice(self),
            29655 => InReach(25) && self.Contains(3222u) && Ice(self),
            41500 => InReach(25) && self.Contains(4327u),
            // Strictly below half HP, including through Guard.
            29515 or 29516 => mobile && InReach(20) && targetHp < 50 && self.Contains(3192u) == (id == 29516),
            41437 => self.Contains(4290u) && InReach(10),
            41436 => self.Contains(3033u) && self.Contains(4289u) && InReach(5),
            41435 => self.Contains(3033u) && self.Contains(4288u) && !self.Contains(4289u) && InReach(5),
            41434 => self.Contains(3033u) && !self.Contains(4288u) && !self.Contains(4289u) && InReach(5),
            41508 => self.Contains(4332u) && InReach(25),
            29537 => mobile && InReach(20) && (target.Contains(3202u) || targetHp <= 25),
            41498 => InReach(30) && (!guard || lethalGuard) && (targetHp <= 40 || enemies >= 2 || hurtAllies > 0),
            41458 => self.Contains(4309u) && InReach(25),
            29554 => self.Contains(2863u) && InReach(25),
            29548 => self.Contains(2863u) && InReach(8),
            29544 or 29543 => self.Contains(2863u) && self.Contains(2858u) == (id == 29544) && InReach(5),
            39190 => mobile && InReach(20) && (!guard || lethalGuard) && !self.Contains(4094u),
            >= 39179 and <= 39182 => InReach(5) && self.Contains(4090u + (id - 39179u)),
            >= 39169 and <= 39173 => InReach(5) && self.Contains(4094u),
            39216 => self.Contains(4118u) && InReach(25),
            _ => false,
        };
    }

    private static bool Fire(ReadOnlySpan<uint> s) => s.Contains(3212u) || s.Contains(3213u) || s.Contains(3381u);
    private static bool Ice(ReadOnlySpan<uint> s) => s.Contains(3214u) || s.Contains(3215u) || s.Contains(3382u);
}
