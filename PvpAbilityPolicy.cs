namespace LocalToolkit;

internal static class PvpAbilityPolicy
{
    internal const uint Purify = 29056, Guard = 29054, Recuperate = 29711, RoleSlot = 43259;
    internal const uint SpeedStar = 43249, SpeedStarBuff = 4478;
    internal const uint Sprint = 29057, Elixir = 29055;

    // Reusing PvP Sprint toggles it off. The faster field buffs are granted
    // automatically by the map, including the short boost on respawn.
    internal static bool CanSprint(bool moving, ReadOnlySpan<uint> statuses)
    {
        if (!moving) return false;
        foreach (var status in statuses)
            if (status is 1342 or 2996 or 2997 or 3125 or 4385 or 1095 or 4478 or 3054 or 3673) return false;
        return true;
    }

    internal static bool SpeedStarReady(uint zoneUse, uint equipped, bool buffed, bool attacking, float gcd) =>
        zoneUse is 18 or 39 && equipped == SpeedStar && !buffed &&
        (Weave(gcd) || (!attacking && gcd == 0));

    internal static bool Low(uint hp, uint max, int percent) =>
        hp > 0 && max > 0 && hp < max && hp * 100UL <= max * (ulong)Math.Clamp(percent, 0, 100);

    internal static bool CanHeal(uint hp, uint max, uint mp, int threshold) =>
        mp >= 2000 && Low(hp, max, Math.Clamp(threshold, 10, 90));

    internal static bool CanGuard(uint hp, uint max, int threshold, ReadOnlySpan<uint> statuses) =>
        Low(hp, max, Math.Clamp(threshold, 5, 50)) && GuardAllowed(statuses);

    internal static bool Incapacitated(ReadOnlySpan<uint> statuses) =>
        statuses.Contains(1343u) || statuses.Contains(3024u); // Stun, Seduced

    internal static bool GuardAllowed(ReadOnlySpan<uint> statuses) => !Incapacitated(statuses) && !statuses.Contains(3021u) &&
        !statuses.Contains(1303u) && !statuses.Contains(3054u) && !statuses.Contains(3673u);

    internal static bool NeedsPurify(uint mp, ReadOnlySpan<uint> statuses)
    {
        if (mp < 2000 || statuses.Contains(3248u)) return false;
        foreach (var status in statuses)
            if (status is 1343 or 1347 or 3219 or 3085) return true;
        return false;
    }

    // Limit automatic survival cooldowns to self-casts. No movement, friendly
    // retargeting, channels, ground placement or abilities that root the player.
    internal static uint JobDefense(uint job, uint hp, uint max, int shield,
        ReadOnlySpan<uint> statuses, float earthSeconds)
    {
        if (job == 20 && statuses.Contains(3171u))
            return Low(hp, max, 60) || earthSeconds is > 0 and <= 2 ? 29483u : 0;
        if (job == 20 && Low(hp, max, 85)) return 29482;
        if (!Low(hp, max, 75)) return 0;
        if (job == 38 && max - hp >= 10000) return 29429;
        if (job == 34 && !statuses.Contains(1240u)) return 29533;
        if (shield > 0) return 0;
        return job switch
        {
            19 => 29067, 24 => 29227, 27 => 29670, 32 => 29093,
            35 => 41496, 37 => 41443, 39 => 29552, 42 => 39211,
            _ => 0,
        };
    }

    internal static bool BoostTool(uint action, ReadOnlySpan<uint> statuses) =>
        !statuses.Contains(3158u) && !statuses.Contains(3149u) && !statuses.Contains(2018u) &&
        (action == 29405 && statuses.Contains(3150u) || action == 29407 && statuses.Contains(3152u));

    internal static bool Weave(float remaining) => float.IsFinite(remaining) && remaining >= .75f;

    // Only the action actually equipped in the shared role slot qualifies.
    internal static bool RoleAttack(uint action, uint hp, uint max, double effective) =>
        hp != 0 && max != 0 && double.IsFinite(effective) && effective > 0 && action switch
        {
            43248 => effective <= (Low(hp, max, 25) ? 18000 : 6000),
            43251 => effective <= 12000,
            43254 or 43257 or 43291 => true,
            _ => false,
        };

    internal static bool RoleSelf(uint action, uint hp, uint max) => action switch
    {
        43244 => Low(hp, max, 60),
        43246 => Low(hp, max, 80),
        43249 or 43250 => true,
        _ => false,
    };

    // 565 means outside the action's effective area, not proof of facing.
    // Only try native auto-face inside geometric range, then revalidate.
    internal static bool MayFace(uint code, bool directional, float edge, float reach, float dot) =>
        code == 565 && directional && edge >= 0 && edge <= reach && dot is >= -1.001f and < .985f;

    internal static bool MaySubstitute(uint recommendation, uint basic, uint failure) =>
        recommendation is > 0 and < PvpTargetPolicy.SingleTarget && basic is > 0 and < PvpTargetPolicy.SingleTarget &&
        basic != recommendation && failure is not (580 or 581);
}
