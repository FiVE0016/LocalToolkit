namespace LocalToolkit;

internal static class PvpExecution
{
    // CN ActionTransient. Primary hit only, using the lower endpoint for
    // variable potency. No DoT ticks, delayed detonations, pet hits, self
    // damage, movement, LB spend or speculative next step of a chain.
    private static int Potency(uint action) => action switch
    {
        41451 or 29535 or 29262 => 2000,
        41452 => 2500,
        41431 or 29406 or 41493 or >= 29107 and <= 29110 or 29547 or >= 39174 and <= 39182 => 4000,
        29653 => 4500,
        29058 or 29074 or 29486 or 29491 or 29492 or 41483 or 29500 or 29504 or 29085 or
            41488 or 29098 or 29128 or 29416 or 29538 or 39157 or 39158 or 39191 => 5000,
        29059 or 29475 or 29075 or 29487 or 29391 or 29223 or 30897 or 29664 or 29666 or 29231 or
            29501 or 29402 or 29403 or 29086 or 29088 or 41434 or 29242 or 29246 or 29523 or 29524 or
            29525 or 41577 or 41486 or 41487 or 41489 or 29099 or 29428 or 29539 or 29548 or 29256 or
            39159 or 39160 or 39192 => 6000,
        29476 => 6500,
        29649 => 6750,
        29060 or 29477 or 29076 or 29488 or 29502 or 29087 or 41435 or 41490 or 29100 or 29102 or
            29417 or 29418 or 29540 or 39161 or 39163 or 39193 or 39194 => 7000,
        29654 or 41485 => 7500,
        29062 or 41430 or 41444 or 41448 or 29495 or 41449 or 29393 or 29665 or 41482 or 29505 or
            29407 or 41468 or 41436 or 29244 or 29248 or 41491 or 41492 or 29101 or 29103 or 29545 or
            29546 or 41456 or 29263 or >= 39168 and <= 39172 or 39195 or >= 39205 and <= 39208 => 8000,
        41445 => 8500,
        29061 or 41446 or 29490 or 29392 or 41464 or 41465 or 41466 or 41964 or 41499 or 29663 or
            30896 or 41474 or 29669 or 41500 or 29104 or 29419 or 39196 or 39198 or 43257 => 9000,
        41428 or 42194 or 29078 or 41432 or 29489 or 29394 or 29655 or 41484 or 29405 or 41469 or
            41454 or 41455 or 41495 or 29259 or 39166 or 39167 => 10000,
        41429 => 11000,
        29650 => 11250,
        29478 or 29077 or 41450 or 29226 or 29658 or 29668 or 29671 or 29503 or 29408 or 29530 or
            29531 or 29420 or 29421 or 29543 or 29544 or 29260 or 41658 or 39199 or 43251 => 12000,
        41473 => 13500,
        39782 or 39783 => 14000,
        29651 => 15000,
        41472 => 16000,
        29506 => 18000,
        _ => 0,
    };

    internal static int Estimate(uint action, ReadOnlySpan<uint> self, uint zone)
    {
        var amount = Potency(action);
        if (amount == 0) return 0;
        if (action is 29405 or 29406 or 29407 && self.Contains(3158u))
            amount = action == 29405 ? 20000 : amount * 3 / 2;
        return Adjust(amount, self, zone);
    }

    // Extra hits admitted only for a Guard check. They must not turn into
    // new gap-closing, ground or limit-break recommendations in TryExecute.
    internal static int GuardEstimate(uint id, uint hp, uint max, ReadOnlySpan<uint> self, uint zone)
    {
        var potency = id switch
        {
            29079 => 500,
            29080 => 1000,
            29065 or 29092 or 29123 or >= 29423 and <= 29427 or 29470 => 2000,
            29496 or 29532 or 29699 => 3000,
            29481 or 29483 or 41442 or 43291 => 4000,
            29130 or 29399 or 29422 => 4500,
            29091 or 29229 or 29493 or 29738 => 6000,
            29700 => 7000,
            29510 or 29526 or 29667 or 29707 or 41433 or 41438 or 41505 or 41508 => 6000,
            29084 or 29097 or 29527 or 29528 or 29530 or 29531 or 29658 or 29736 or 41509 or 41511 or 43243 => 8000,
            29253 or 29404 or 41467 => 10000,
            29071 => 11000,
            29072 or 29469 or 29515 or 29516 or 39173 or 39186 or 41458 or 41498 => 12000,
            29073 => 13000,
            29657 or 39190 => 15000,
            29499 or 29554 or 39216 or 41437 => 16000,
            29230 => 18000,
            41480 or 41481 or 43252 => 20000,
            29537 => 24000,
            29415 => 40000,
            43248 => (ulong)hp * 4 <= max ? 18000 : 6000,
            _ => 0,
        };
        return potency > 0 ? Adjust(potency, self, zone) : Estimate(id, self, zone);
    }

    private static int Adjust(int amount, ReadOnlySpan<uint> self, uint zone)
    {
        if (self.Contains(3256u)) amount = amount * 90 / 100; // Orogeny
        if (self.Contains(3106u)) amount = amount * 70 / 100; // Celestial River, strongest phase
        if (self.Contains(4333u)) amount = amount * 67 / 100; // 41510
        if (self.Contains(4480u)) amount = amount * 67 / 100; // 43254
        if (self.Contains(3232u) || self.Contains(3166u)) amount /= 2;

        // Planning margins, not server constants. Reserve extra for
        // unobserved job modifiers in Frontline and Rival Wings.
        return zone is 376 or 431 or 554 or 888 or 1273 or 1313 or 729 or 791
            ? amount * 45 / 100 : amount * 90 / 100;
    }

    internal static bool Lethal(uint action, double effectiveHp, ReadOnlySpan<uint> self = default, uint zone = 0) =>
        effectiveHp > 0 && effectiveHp <= Estimate(action, self, zone);
}
