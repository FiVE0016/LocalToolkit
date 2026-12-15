namespace LocalToolkit;

/// <summary>Only identities are retained across framework ticks. Never dereference a saved address.</summary>
internal static class JobGaugeOrder
{
    // JobHud names from API 15. Some use UI identifiers rather than the class/job abbreviation.
    internal static readonly string[] Names =
    [
        "JobHudACN0", "JobHudAST0", "JobHudBLM0", "JobHudBLM1", "JobHudBRD0",
        "JobHudDNC0", "JobHudDNC1", "JobHudDRG0", "JobHudDRK0", "JobHudDRK1",
        "JobHudGFF0", "JobHudGFF1", "JobHudGNB0", "JobHudMCH0", "JobHudMNK0",
        "JobHudMNK1", "JobHudNIN0", "JobHudNIN1", "JobHudPLD0", "JobHudRDB0",
        "JobHudRDB1", "JobHudRDM0", "JobHudRPM0", "JobHudRPM1", "JobHudRRP0",
        "JobHudRRP1", "JobHudSAM0", "JobHudSAM1", "JobHudSCH0", "JobHudSMN0",
        "JobHudSMN1", "JobHudWAR0", "JobHudWHM0", "JobHudXBM0",
    ];

    internal readonly record struct Unit(nint Address, ushort Id);
    internal readonly record struct Place(uint Layer, Unit Before, Unit After)
    {
        // IDs may be recycled or transferred to a different layer while a gauge is at the back.
        internal ushort PreviousId(ReadOnlySpan<Unit> layer) => layer.Contains(Before) ? Before.Id : (ushort)0;
        internal ushort NextId(ReadOnlySpan<Unit> layer) => layer.Contains(After) ? After.Id : (ushort)0;
    }

    internal enum Decision { AlreadyBehind, Move, LeaveAlone }

    internal static Decision Decide(int layerIndex, int index, int leadingGauges, bool managed)
    {
        if (layerIndex == 0 && index < leadingGauges) return Decision.AlreadyBehind;
        // A new sibling on the same layer can move ahead of a gauge. If someone actually
        // moved the gauge to a different layer, relinquish control until the next setup.
        return managed && layerIndex != 0 ? Decision.LeaveAlone : Decision.Move;
    }

    internal static Place BehindUi(uint layer, ReadOnlySpan<Unit> items, int leadingGauges) =>
        new(layer, leadingGauges > 0 ? items[leadingGauges - 1] : default,
            leadingGauges < items.Length ? items[leadingGauges] : default);

    internal static Place Original(uint layer, ReadOnlySpan<Unit> items, int index) =>
        new(layer, index > 0 ? items[index - 1] : default, index + 1 < items.Length ? items[index + 1] : default);

    // The first native list is the back layer. Check the layer field against actual membership
    // before using its value, rather than guessing from the names of the layer lists.
    internal static bool TryBackLayer(int layerIndex, uint depth, out uint backLayer)
    {
        backLayer = 0;
        if (layerIndex < 0 || (depth != layerIndex && depth != layerIndex + 1)) return false;
        backLayer = depth - (uint)layerIndex;
        return true;
    }
}
