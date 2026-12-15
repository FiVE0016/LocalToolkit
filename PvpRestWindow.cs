using System.Numerics;

namespace LocalToolkit;

internal sealed class PvpRestWindow
{
    internal const float Radius = 25;
    private Vector3 origin;
    private long since, previous;
    private bool tracking;
    internal long ElapsedMs => tracking ? previous - since : 0;

    // Field objects can be classified as hostile. Only exclude identified
    // noncombat objects. Hidden traps and pets can still interrupt a cast.
    internal static bool Harmless(uint zone, uint baseId, uint nameId) =>
        (baseId == PvpTurretPolicy.CrystalBase && nameId == PvpTurretPolicy.CrystalName &&
            PvpTurretPolicy.CrystalMap(zone)) ||
        (zone is 1116 or 1117 && baseId == 15774 && nameId == 6091) || // reward
        (zone is 1034 or 1060 && baseId == 14472 && nameId == 11353) || // feather
        (baseId == 8016 && nameId == PvpTargetPolicy.Dummy);

    internal static bool NeedsRecovery(uint hp, uint maximum, uint mp, uint maxMp) =>
        hp > 0 && hp <= maximum && mp <= maxMp && (hp < maximum || mp < maxMp);

    internal void Reset() => tracking = false;

    internal bool Ready(long now, Vector3 at, bool moving, bool enemy)
    {
        if (moving || enemy || !float.IsFinite(at.LengthSquared()))
        {
            Reset();
            return false;
        }
        if (!tracking || now < previous || now - previous > 300 || Vector3.DistanceSquared(origin, at) > .01f)
        {
            since = now;
            origin = at;
            tracking = true;
        }
        previous = now;
        return now - since >= 1000;
    }
}

// Require consecutive blocked probes only when the enemy is still in reach.
// An unobstructed attack, manual input or a gap in checks starts a new window.
internal sealed class PvpSprintWindow
{
    internal const int GraceMs = 800;
    private long since, previous;
    private bool blocked;
    internal void Reset() => blocked = false;

    internal bool Ready(long now, bool obstructed)
    {
        if (!obstructed)
        {
            Reset();
            return true;
        }
        if (!blocked || now < previous || now - previous > 250) since = now;
        previous = now;
        blocked = true;
        return now - since >= GraceMs;
    }
}
