namespace LocalToolkit;

internal static class PvpGuardImpact
{
    // Piercing actions still need a damageable target, but never a Guard history.
    internal static bool CheckTarget(uint id) => PvpMitigation.PiercesGuard(id) || Reserve(id);

    // Do not deadlock the normal combo behind a transformed basic button.
    // Soul Resonance starts an offensive LB even though its own packet deals no damage.
    internal static bool Reserve(uint id) => id is 29662 or 29485 or 43245 ||
        Valuable(id) && !PvpMitigation.PiercesGuard(id) && id is not
        (29061 or 41428 or 41429 or 41444 or 41445 or 41446 or 29478 or 29078 or
         41449 or 29489 or 41450 or 29392 or 41499 or 30896 or 29650 or 29651 or 29655 or
         41473 or 41474 or 29665 or 41482 or 41500 or 41468 or 41434 or 41435 or 41436 or
         29527 or 29528 or 41491 or 29101 or 29419 or 29543 or 29544 or 41456 or
         39169 or 39170 or 39171 or 39172 or 39195 or 39196);

    // CN PvP Action/ActionTransient, resolved player actions only. Include hits
    // that can reach 8,000, burst sequences and offensive LB follow-ups. This
    // is a cost classification, never a damage or kill estimate. Guard breaks,
    // pure setup and defensive fields stay out. Mixed skills still need an
    // offensive target, and Guard piercing is checked separately by the caller.
    internal static bool Valuable(uint id) => id switch
    {
        29061 or 29062 or 29071 or 29072 or 29073 or 41428 or 41429 or 42194 => true, // PLD
        29478 or 29483 or 41444 or 41445 or 41446 or 41448 or 41509 => true, // MNK
        29077 or 29078 or 29080 or 29084 or 29736 or 41432 or 41433 => true, // WAR
        29489 or 29490 or 29492 or 29495 or 29497 or 29499 or 41449 or 41450 => true, // DRG
        29392 or 29393 or 29394 or >= 41464 and <= 41467 or 41964 => true, // BRD
        29226 or 29230 or 41499 => true, // WHM
        29650 or 29651 or 29655 or 29657 or 29658 or 29663 or 30896 or
            41473 or 41474 or 41480 or 41481 => true, // BLM
        29665 or 29668 or 29669 or 29671 or 29673 or 41482 or 41484 or 41485 => true, // SMN
        41500 => true, // SCH
        29503 or 29504 or 29505 or 29506 or 29515 or 29516 => true, // NIN
        >= 29404 and <= 29409 or 29412 or 29415 or 41468 or 41469 or 41470 => true, // MCH
        29088 or 29097 or >= 41434 and <= 41438 => true, // DRK
        29244 or 29248 or 29253 or 41508 => true, // AST
        29527 or 29528 or 29530 or 29531 or 29537 or 41454 or 41455 => true, // SAM
        41491 or 41492 or 41495 or 41498 => true, // RDM
        29101 or 29103 or 29104 or 29128 or 29130 or 29469 or 41511 => true, // GNB
        >= 29419 and <= 29427 or 29470 or 41472 => true, // DNC
        29543 or 29544 or 29545 or 29546 or 29549 or 29554 or 41456 or 41457 or 41458 => true, // RPR
        29259 or 29260 or 29263 or 41658 => true, // SGE
        >= 39166 and <= 39173 or 39186 or 39190 => true, // VPR
        39195 or 39196 or 39198 or 39199 or >= 39205 and <= 39208 or
            39216 or 39782 or 39783 => true, // PCT
        43243 or 43248 or 43251 or 43252 or 43257 => true, // selectable role actions
        _ => false,
    };

    // Planning horizon, not a per-action animation or server lock. Action has
    // cast time but no universal damage-application time. Allow a wider margin
    // for offensive LBs and ground deployments. The observed request-to-effect
    // interval already includes the cast. A fast acknowledgement alone cannot
    // shorten the minimum window, particularly for delayed or multi-hit skills.
    internal static int EstimateMs(uint id, int castMs, int observedMs = 0)
    {
        if (id is 29409 or 29549) return 8500; // Both damage marks can run their full eight seconds.
        const int cap = 4000; // one full Guard, also the maximum Sky High duration
        var margin = id switch
        {
            29497 or 29130 => cap, // Sky High or the full Relentless Rush sequence
            29412 => 3200, // first turret pulse
            29415 => PvpFinisherPolicy.ImpactMs,
            29097 or 29130 or 29230 or 29499 or 29515 or 29516 or 29537 or 29673 or
                39190 or 41480 or 41481 or 41498 or 43252 => 1200,
            _ => 800,
        };
        var predicted = Math.Clamp(castMs, 0, cap) + margin;
        return Math.Min(cap, Math.Max(predicted, observedMs));
    }
}
