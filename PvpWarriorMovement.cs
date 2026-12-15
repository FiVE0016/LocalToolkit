namespace LocalToolkit;

internal static class PvpWarriorMovement
{
    // Compare consecutive samples only. Ignore jitter, teleports and gaps in tracking.
    private static float OutwardSpeed(float distance, float previous, long elapsedMs)
    {
        if (elapsedMs is < 60 or > 200 || !float.IsFinite(distance) || !float.IsFinite(previous) ||
            previous < 0 || distance - previous < .05f) return 0;
        var speed = (distance - previous) * 1000f / elapsedMs;
        return speed <= 32 ? speed : 0;
    }

    // Melee uses the gap between hitboxes. Demote a rapidly departing enemy
    // only when the estimated gap in 180 ms exceeds weaponskill range.
    internal static bool Leaving(float edge, float previous, long elapsedMs)
    {
        var speed = OutwardSpeed(edge, previous, elapsedMs);
        return speed > 12 && edge + speed * .18f > 5;
    }

    // Self-centred circles use player centre to target edge, not the melee gap.
    internal static bool RiskyCircle(uint action, float distance, float previous, long elapsedMs) =>
        action is PvpWarriorPolicy.Orogeny or PvpWarriorPolicy.Cyclone &&
        distance is >= 5.5f and <= 6 && distance + OutwardSpeed(distance, previous, elapsedMs) * .18f > 6;
}
