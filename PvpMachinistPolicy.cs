using System.Numerics;

namespace LocalToolkit;

internal static class PvpMachinistPolicy
{
    internal const uint Job = 31, Basic = 29402, Blazing = 41468, Scatter = 29404, Drill = 29405,
        Bio = 29406, Anchor = 29407, Saw = 29408, Wildfire = 29409, Turret = 29412, Analysis = 29414,
        Spite = 29415, FullMetal = 41469, Detonate = 41470;

    // No effect IDs, old Heat Blast or pet-only Aether Mortar.
    internal static bool PlayerSkill(uint id) => id is Basic or Blazing or Scatter or Drill or Bio or
        Anchor or Saw or Wildfire or Turret or Analysis or Spite or FullMetal or Detonate;

    internal static bool FullMode(bool rotation, uint job, bool enabled) => rotation && job == Job && enabled;

    // A failed repeat of a Wrath button can arrive as the original virtual
    // button or as the resolved weaponskill, depending on hook order.
    internal static bool DeferInput(uint job, uint button, bool soft, ulong visible, ulong target) =>
        job == Job && !soft && (target is 0 or 0xE0000000 || target == visible) &&
        button is PvpTargetPolicy.SingleTarget or Basic or Blazing or Drill or Bio or Anchor or Saw or FullMetal;

    // If A recommends Drill, Drill can prefer a guarded B, whose Wrath
    // recommendation is Basic and ranks A first again. Revalidate the
    // original A/Drill pair instead of transferring B's choice to A.
    internal static bool RestoreFirst(uint job, ulong first, uint action, ulong second, ulong reranked) =>
        job == Job && first is not (0 or 0xE0000000) && first == reranked && second != first &&
        action is Basic or Blazing or Drill or Bio or Anchor or Saw or FullMetal or Wildfire;

    internal static bool CanFinish(double effectiveHp) => effectiveHp is > 0 and <= 40000;

    internal static bool ShouldDetonate(float seconds) => seconds is > 0 and <= 1.4f;

    // Only demote a target near the cast boundary if the relative distance
    // is growing. The sole in-range enemy is still a valid fallback.
    internal static bool LeavingRange(float edge, float previousEdge, long elapsed) =>
        edge >= 24 && elapsed is >= 250 and <= 1200 && float.IsFinite(previousEdge) &&
        edge - previousEdge > .001f * elapsed && edge + (edge - previousEdge) * 900 / elapsed > 25;

    internal static bool TurretReach(Vector3 origin, Vector3 position) =>
        Vector3.DistanceSquared(origin, position) <= 25 * 25;

    internal static bool TurretWindow(float gcd) => gcd == 0 || PvpAbilityPolicy.Weave(gcd);

    // CN Blast Charge has NeedToFaceTarget=false. A 565 on that row
    // cannot establish whether a different, directional attack can turn.
    internal static uint AlternateProbe(uint failure, uint adjustedBasic) =>
        adjustedBasic == Blazing ? Blazing : failure == 565 && adjustedBasic == Basic ? FullMetal : 0;

    internal static uint Tool(ReadOnlySpan<uint> statuses)
    {
        if (statuses.Contains(3150u)) return Drill;
        if (statuses.Contains(3151u)) return Bio;
        if (statuses.Contains(3152u)) return Anchor;
        if (statuses.Contains(3153u)) return Saw;
        return 0;
    }
}
