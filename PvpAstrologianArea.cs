using System.Numerics;

namespace LocalToolkit;

// Coverage is only a tie-breaker. The existing rank owns target preference,
// execution and party focus, and the game still checks the primary target.
internal static class PvpAstrologianArea
{
    internal static int Radius(uint action) => action switch
    {
        29244 or 29248 => 8, // Gravity II and its Double Cast
        41508 => 5,          // Oracle
        _ => 0,
    };

    internal static bool Eligible(uint action, ReadOnlySpan<uint> target, ReadOnlySpan<uint> self) =>
        Radius(action) > 0 && !PvpGuardPolicy.Guarded(target) && PvpMitigation.DamageTaken(action, target, self) > 0;

    internal static int Coverage(uint action, Vector3 center, ReadOnlySpan<Vector3> contacts)
    {
        var radius = Radius(action);
        if (radius == 0) return 0;
        var count = 0;
        foreach (var position in contacts)
            if (Vector3.DistanceSquared(center, position) <= radius * radius) ++count;
        return count;
    }
}
