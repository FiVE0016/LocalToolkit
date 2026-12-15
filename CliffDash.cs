using System.Numerics;

namespace LocalToolkit;

// Serialized per skill. Game leaves the original signed distance unchanged.
public enum DashDirection
{
    Game = 0,
    CharacterForward = 1,
    CharacterBackward = 2,
    CameraForward = 3,
    CameraBackward = 4,
}

internal static class CliffDash
{
    // PvE Action and ActionTransient from the CN client. Range only bounds a supplied
    // destination. Neither Range nor EffectRange is a substitute for a dash distance.
    private static int TargetRange(uint actionId) => actionId switch
    {
        41595 or 46604 => 15, // Phantom Kick, Steadfast Stance
        96 or 7386 or 7492 or 11389 or 16461 or 16480 or 22353 or 22354 or 25753 or 25762 or
            25777 or 34646 or 36926 or 36934 or 36951 or 44893 => 20,
        155 or 7506 or 12982 or 18325 or 24295 or 25835 or 44930 or 44931 => 25,
        _ => 0,
    };

    internal static bool IsTargetDash(uint actionId) => TargetRange(actionId) != 0;
    private static bool IsTargetBackstep(uint actionId) => actionId is 112 or 7493 or 7515;
    internal static bool UsesTarget(uint actionId) => IsTargetDash(actionId) || IsTargetBackstep(actionId);

    // Only these skills have a fixed distance along a facing. The index also
    // identifies one bit in the read-only availability snapshot for this frame.
    internal static ReadOnlySpan<uint> DirectionalActions => [94, 24402, 12983, 16010, 23918, 24401, 34684, 37008, 41600];
    internal static uint RequiredJob(uint actionId) => actionId switch
    {
        94 => 22, // DRG
        16010 => 38, // DNC
        24401 or 24402 => 39, // RPR
        34684 => 42, // PCT
        37008 => 24, // WHM
        _ => 0, // Duty actions
    };

    internal static int FacingDistance(uint actionId) => actionId switch
    {
        94 or 24402 => -15, // Elusive Jump, Hell's Egress
        12983 => -10, // Backstep L
        16010 or 23918 => 10, // En Avant, Lost Impetus
        24401 or 34684 or 37008 or 41600 => 15, // Hell's Ingress, Smudge, Aetherial Shift, Occult Featherfoot
        _ => 0,
    };

    internal static bool Unavailable(uint mask, uint actionId)
    {
        if (mask == 0) return false;
        var index = DirectionalActions.IndexOf(actionId);
        return index >= 0 && (mask & (1u << index)) != 0;
    }

    // Preserve the client's own reasons for refusing actions (cooldown, etc.).
    internal static uint FilterStatus(uint status, uint mask, uint actionId) =>
        status == 0 && Unavailable(mask, actionId) ? 581u : status;

    // Use confirmed positions only. Cloud Skim has no confirmed fixed distance in the tooltip.
    private static int GroundRange(uint actionId) => actionId switch
    {
        2262 => 20, // Shukuchi
        11401 => 15, // Loom
        7419 => 25, // Between the Lines
        24403 => 30, // Regress
        44898 or >= 45038 and <= 45041 => 10, // Cloud Skim
        _ => 0,
    };

    internal static bool UsesGround(uint actionId) => GroundRange(actionId) != 0;
    private static bool UsesInput(uint actionId) => actionId is 49078 or >= 50473 and <= 50476;
    internal static bool CanPredict(uint actionId, bool executing) => UsesTarget(actionId) ||
        FacingDistance(actionId) != 0 || UsesInput(actionId) || (executing && UsesGround(actionId));

    // As in BossMod's AllowDashToTarget, approach the near side of the hitbox.
    // Large bosses may have a center outside the playable arena.
    internal static Vector2? TargetContact(Vector2 origin, Vector2 target, float playerRadius, float targetRadius)
    {
        var radii = playerRadius + targetRadius;
        var delta = target - origin;
        var distance = delta.Length();
        if (!float.IsFinite(distance) || !float.IsFinite(radii) || playerRadius < 0 || targetRadius < 0) return null;
        return distance <= radii ? origin : origin + delta * ((distance - radii) / distance);
    }

    // For target dashes, pass TargetContact. Backsteps need the actual target center.
    // Rotation is the current facing. Camera azimuth points back towards the camera.
    internal static bool TryDestination(uint actionId, Vector2 origin, float rotation, Vector2? target,
        Vector2? ground, Vector2? movement, out Vector2 destination,
        DashDirection mode = DashDirection.Game, float? cameraAzimuth = null)
    {
        destination = default;
        if (!Finite(origin)) return false;

        var distance = FacingDistance(actionId);
        Vector2 result;
        if (distance != 0)
        {
            if (mode is DashDirection.CharacterForward or DashDirection.CharacterBackward)
                distance = mode == DashDirection.CharacterForward ? Math.Abs(distance) : -Math.Abs(distance);
            else if (mode is DashDirection.CameraForward or DashDirection.CameraBackward &&
                cameraAzimuth is { } azimuth && float.IsFinite(azimuth))
            {
                rotation = azimuth;
                distance = mode == DashDirection.CameraForward ? -Math.Abs(distance) : Math.Abs(distance);
            }
            if (!float.IsFinite(rotation)) return false;
            var (sin, cos) = MathF.SinCos(rotation);
            result = origin + new Vector2(sin, cos) * distance;
        }
        else if (IsTargetBackstep(actionId)) // Repelling Shot, Hissatsu: Yaten, Displacement
        {
            if (target is not { } center || !TryUnit(origin - center, out var away)) return false;
            result = origin + away * (actionId == 7515 ? 15 : 10);
        }
        else if (UsesInput(actionId)) // Step Forth
        {
            if (movement is not { } input || !TryUnit(input, out var direction)) return false;
            result = origin + direction * 10;
        }
        else
        {
            var range = TargetRange(actionId);
            if (range != 0)
            {
                if (target is not { } contact) return false;
                result = contact;
            }
            else
            {
                range = GroundRange(actionId);
                if (range == 0 || ground is not { } point || point == Vector2.Zero) return false;
                result = point;
            }
            if (Vector2.DistanceSquared(origin, result) > range * range + 0.001f) return false;
        }

        if (!Finite(result) || result == origin) return false;
        destination = result;
        return true;
    }

    private static bool Finite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);

    private static bool TryUnit(Vector2 delta, out Vector2 direction)
    {
        direction = default;
        var length = delta.Length();
        if (!float.IsFinite(length) || length < 0.001f) return false;
        direction = delta / length;
        return true;
    }
}
