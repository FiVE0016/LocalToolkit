namespace LocalToolkit;

// A queue entry may outlive the selection that created it. Never borrow the
// current hard target for a queued cast, a soft target or an execution callback.
internal static class PvpManualGuardPolicy
{
    private static ulong Known(ulong id) => id is 0xE0000000 or ulong.MaxValue ? 0 : id;

    // Independent from the optional protection against an enemy's Guard.
    internal static bool ExcludeDummies(bool duelBlocksPractice, bool targeting, bool rotation) =>
        duelBlocksPractice && (targeting || rotation);

    internal static ulong Target(ulong requested, ulong queued, ulong visible, bool useVisible, bool soft = false)
    {
        // Soft targets and divergent queue IDs are ambiguous until execution.
        if (soft || (Known(requested) != 0 && Known(queued) != 0 && requested != queued)) return 0;
        if (requested is not (0 or 0xE0000000)) return Known(requested);
        if (queued is not (0 or 0xE0000000)) return Known(queued);
        return useVisible ? Known(visible) : 0;
    }

    internal static bool Directed(uint id, bool pvp, bool hostile, bool ground, uint category, int range,
        bool mixed = false, bool final = false) =>
        id is > 0 and < PvpTargetPolicy.SingleTarget && pvp && hostile && !ground && (!mixed || final) &&
        category is 2 or 3 or 4 or 15 && range is > 0 and <= 50 &&
        // These four hostile-or-friendly dashes do not attack their target.
        id is not (29261 or 29484 or 29660 or 39184);

    internal static bool Sent(bool accepted, ushort before, ushort after) =>
        accepted && after != 0 && after != before;
}
