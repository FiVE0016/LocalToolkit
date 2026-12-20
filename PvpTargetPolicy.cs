namespace LocalToolkit;

internal static class PvpTargetPolicy
{
    internal const uint Den = 250, Dummy = 541, SingleTarget = 1_000_000;

    // A real hostile skill to validate reach for a self buff / point-blank AoE.
    // A missing or paused Wrath recommendation must never start a rotation.
    internal static uint BasicAttack(uint jobId) => jobId switch
    {
        19 => 29058, 21 => 29074, 32 => 29085, 37 => 29098,
        24 => 29223, 28 => 29231, 33 => 29242, 40 => 29256,
        20 => 29475, 22 => 29486, 30 => 29500, 34 => 29523, 39 => 29538, 41 => 39157,
        23 => 29391, 31 => 29402, 38 => 29416,
        25 => 29649, 27 => 29664, 35 => 41486, 42 => 39191,
        _ => 0,
    };

    internal const string ToggleMacro = "/ltpvp toggle";

    internal static bool Preferred(bool enabled, ulong visible, ulong candidate) =>
        enabled && visible is not (0 or 0xE0000000) && visible == candidate;

    internal static bool CoversSelected(uint id, bool ground, int range, int radius, float distance,
        float ownRadius, float otherRadius, float lateral)
    {
        if (!float.IsFinite(distance) || distance < 0) return false;
        if (id == 29097 && (!float.IsFinite(lateral) || MathF.Abs(lateral) > 1 + otherRadius)) return false;
        if (ground && range > 0) return distance <= range + ownRadius + otherRadius;
        return radius > 0 ? distance <= radius + otherRadius :
            distance <= (id == 29662 ? 25 : 0) + ownRadius + otherRadius;
    }

    internal static bool DeferManualPause(uint button, bool targeting, ulong visible, ulong target) =>
        targeting && button == SingleTarget && visible == 0 && target is 0 or 0xE0000000;

    // Login defaults are independent of subsequent PvP scene transitions.
    internal static bool SessionEnabled(bool wasLoggedIn, bool loggedIn, bool startEnabled, bool current) =>
        loggedIn && (wasLoggedIn ? current : startEnabled);

    internal static bool? SessionSwitch(string argument, bool current) => argument.Trim().ToLowerInvariant() switch
    {
        "on" => true, "off" => false, "toggle" => !current,
        "" or "status" => current, _ => null,
    };

    internal static bool MayRotate(bool enabled, bool pvp, uint territory, bool practice, bool drawn,
        bool casting, bool queued, bool locked, bool guarding, bool manual, bool whileSheathed = false,
        PvpDuel duel = default) =>
        enabled && pvp && territory != 0 && (territory != Den || (duel.BlocksPractice ? duel.CanFight : practice)) &&
        (drawn || whileSheathed) &&
        !casting && !queued && !locked && !guarding && !manual;

    internal static bool Eligible(uint territory, bool player, uint npcName, uint entity = 0, PvpDuel duel = default)
    {
        if (territory != Den) return territory != 0 && player;
        if (duel.BlocksPractice) return player && duel.Allows(entity);
        return !player && npcName == Dummy;
    }

    internal static bool IsMonkStep(uint action) => action is
        29475 or 29476 or 29477 or 41444 or 41445 or 41446 or 29478;

    // WAR's individual actions are not a transforming combo button. Resolve
    // route 51 from the client's live combo, including manual steps and expiry.
    internal static uint WarriorStep(uint previous, float remaining, bool innerRelease) =>
        innerRelease ? 29078u : !float.IsFinite(remaining) || remaining <= 0 ? 29074u :
        previous switch { 29074 => 29075u, 29075 => 29076u, _ => 29074u };

    // Never spend a movement action via the rotation. The limit break and
    // equipped role skill each have their own checks outside the combo.
    internal static bool WarriorNeedsStep(uint job, uint recommendation, bool automatic) =>
        automatic && job == 21 && recommendation is 29079 or 29084 or 29083 or 43244;

    // These enabled presets can hold the ST button indefinitely. Keep LB,
    // Thunderclap and Riddle of Earth manual while continuing normal attacks.
    internal static bool UseNormalAttack(uint job, uint recommendation) =>
        (job == 20 && recommendation is 29482 or 29483 or 29484 or 29485) ||
        (job == 31 && recommendation == 29415);

    // Never turn a heal, mobility tool or LB into an automatic hostile action.
    // Only offensive setup and point-blank actions need a self target.
    internal static bool OffensiveSelf(uint action) => action is
        29080 or 29082 or 29736 or 41433 or 29095 or 41438 or 41511 or 29253 or 29258 or
        29481 or 29496 or 29507 or 29511 or 29526 or 29527 or 29528 or 29536 or
        39189 or 29414 or 29422 or 29657 or 41494 or 39213;

    internal static double EffectiveHp(uint hp, uint maxHp, int shieldPercent, double damageTaken)
    {
        if (hp == 0 || maxHp == 0 || !double.IsFinite(damageTaken) || damageTaken <= 0)
            return double.PositiveInfinity;
        return (hp + maxHp * (Math.Max(0, shieldPercent) / 100.0)) / damageTaken;
    }

    internal readonly record struct Rank(double Hp, bool Current, float Distance, ulong Id, int Focus = 0,
        bool Leaving = false, int Coverage = 0, bool Lethal = false, int Window = 0, int LimitPriority = 0,
        int GuardWindow = 0)
    {
        // A valid selected turn takes precedence over a ready shot at someone else.
        // Only candidates that passed the facing and visibility checks reach here.
        internal bool PreferTurnOver(Rank ready, bool preferCurrent) =>
            Id != 0 && (ready.Id == 0 || preferCurrent && Current && !ready.Current);

        internal bool BetterTurnThan(Rank previous, bool preferCurrent, uint code, bool directional,
            float reach, float dot) => PvpAbilityPolicy.MayFace(code, directional, Distance, reach, dot) &&
            BetterThan(previous, preferCurrent);

        internal bool BetterThan(Rank other, bool preferCurrent)
        {
            if (!double.IsFinite(Hp) || !float.IsFinite(Distance)) return false;
            if (other.Id == 0) return true;
            if (preferCurrent && Current != other.Current) return Current;
            if (LimitPriority != other.LimitPriority) return LimitPriority > other.LimitPriority;
            if (Lethal != other.Lethal) return Lethal;
            if (Focus != other.Focus) return Focus > other.Focus;
            if (Leaving != other.Leaving) return !Leaving;
            if (Coverage != other.Coverage) return Coverage > other.Coverage;
            if (GuardWindow != other.GuardWindow && Math.Floor(Hp / 10000) == Math.Floor(other.Hp / 10000))
                return GuardWindow > other.GuardWindow;
            // A short opening is only a tiebreaker among similarly injured targets.
            if (Window != other.Window && Math.Floor(Hp / 10000) == Math.Floor(other.Hp / 10000))
                return Window > other.Window;
            if (Hp != other.Hp) return Hp < other.Hp;
            if (Current != other.Current) return Current;
            return Distance != other.Distance ? Distance < other.Distance : Id < other.Id;
        }
    }
}
