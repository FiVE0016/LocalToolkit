using static LocalToolkit.JobGaugeOrder;

namespace LocalToolkit;

internal static class QuickPanelOrder
{
    internal const string AddonName = "QuickPanel";
    // This is the only panel/chat pairing verified on the CN client. Do not infer a
    // destination from another window, a system layer or the last entry of a list.
    internal const uint Normal = 4, Raised = 5;

    internal static bool MatchesName(ReadOnlySpan<byte> name) => name.StartsWith("QuickPanel\0"u8);

    internal static bool CanRaise(uint depth, uint? chatDepth, bool root, bool attempted, bool stable, bool hasCapacity)
        => depth == Normal && chatDepth == Normal && root && !attempted && stable && hasCapacity;

    internal static bool CanRestore(Unit current, Unit? owned, uint depth, bool root, bool hasCapacity)
        => current.Id != 0 && current.Address != 0 && current == owned && depth == Raised && root && hasCapacity;

    internal static bool Above(uint depth, ushort draw, uint chatDepth, ushort chatDraw)
        => depth > chatDepth && draw is > 0 and < ushort.MaxValue &&
            chatDraw is > 0 and < ushort.MaxValue && draw > chatDraw;
}
