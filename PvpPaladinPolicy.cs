namespace LocalToolkit;

internal static class PvpPaladinPolicy
{
    internal const uint Job = 19, Fast = 29058, Riot = 29059, Royal = 29060, Atonement = 29061,
        Holy = 29062, Intervene = 29065, Guardian = 29066, Sheltron = 29067, Phalanx = 29069,
        Faith = 29071, Truth = 29072, Valor = 29073, Supplication = 41428, Sepulchre = 41429,
        Smite = 41430, Imperator = 41431, Confiteor = 42194, Rampart = 43244, Hallowed = 1302;

    internal static bool Attack(uint id) => id is Fast or Riot or Royal or Atonement or Holy or
        Faith or Truth or Valor or Supplication or Sepulchre or Smite or Imperator or Confiteor;

    internal static bool Recommendation(uint id) =>
        Attack(id) || id is Intervene or Sheltron or Phalanx or Rampart;

    internal static bool FullGuard(ReadOnlySpan<uint> effects) =>
        effects.Contains(3054u) && !effects.Contains(3673u);

    // Shield Smite itself weakens Guard. Do not divert it or a preferred manual target.
    internal static bool PreferExposed(uint id, bool keepSelected, ReadOnlySpan<uint> effects) =>
        !keepSelected && id is Faith or Truth or Valor or Confiteor or Holy or Atonement or Supplication or Sepulchre &&
        FullGuard(effects);

    // A delayed Confiteor acknowledgement can leave a server-side GCD after
    // group 58 clears locally. Bound the extra wait, even for very late replies.
    internal static bool Recovering(long requested, long confirmed, long now) =>
        requested > 0 && confirmed - requested >= 800 && now >= confirmed &&
        now - confirmed < 2400 && now - requested < 3400;

    internal static uint Step(uint previous, float remaining, ReadOnlySpan<uint> statuses)
    {
        if (statuses.Contains(4282u)) return Sepulchre;
        if (statuses.Contains(4281u)) return Supplication;
        if (statuses.Contains(2015u)) return Atonement;
        if (!float.IsFinite(remaining) || remaining <= 0) return Fast;
        return previous switch { Fast => Riot, Riot => Royal, _ => Fast };
    }

    internal static bool HealWithHoly(uint hp, uint max, int missing) =>
        missing is >= 0 and <= 6000 && hp > 0 && hp <= max && max - hp >= missing;

    internal static bool ProtectAlly(uint hp, uint max, float distanceSquared, ReadOnlySpan<uint> effects) =>
        distanceSquared is >= 0 and <= 225 && PvpAbilityPolicy.Low(hp, max, 50) &&
        !effects.Contains(Hallowed) && !effects.Contains(3210u);

    internal static bool UsePhalanx(uint hp, uint max, int allies, int units, int capacity, ReadOnlySpan<uint> self, bool underFocus = false) =>
        capacity > 0 && units == capacity && hp > 0 && hp <= max &&
        !self.Contains(Hallowed) && !self.Contains(3250u) && !PvpAbilityPolicy.Incapacitated(self) &&
        (PvpAbilityPolicy.Low(hp, max, underFocus ? 55 : 40) || allies >= 2);

    internal readonly record struct Options(bool Smite, bool Imperator, bool Confiteor, bool Holy, bool Blades);

    // Only direct attacks are emitted. The two buttons that change after
    // Imperator and Phalanx must already have transformed on the client.
    internal static int Order(Span<uint> ids, Options enabled, uint blade, uint spell, uint step,
        bool combat, float gcd, bool holyHp, bool recovering = false)
    {
        var count = 0;
        var ready = gcd == 0 && !recovering;
        if (ready)
        {
            if (enabled.Blades && blade is Faith or Truth or Valor) ids[count++] = blade;
            if (enabled.Confiteor && spell == Confiteor) ids[count++] = Confiteor;
            if (enabled.Smite && combat) ids[count++] = Smite;
        }
        if (enabled.Imperator && spell == Imperator && (gcd == 0 || PvpAbilityPolicy.Weave(gcd)))
            ids[count++] = Imperator;
        if (!ready) return count;
        if (step is Atonement or Supplication or Sepulchre) ids[count++] = step;
        if (enabled.Holy && holyHp) ids[count++] = Holy;
        if (step is Fast or Riot or Royal) ids[count++] = step;
        return count;
    }
}
