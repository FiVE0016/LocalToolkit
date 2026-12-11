namespace LocalToolkit;

internal readonly record struct GlamourRestoreKey(uint DresserIndex, uint DresserItemId, int? SheetSlot);

internal readonly record struct GlamourRestoreCandidate(uint DresserIndex, uint DresserItemId, int? SheetSlot, uint ItemId)
{
    internal GlamourRestoreKey Key => new(DresserIndex, DresserItemId, SheetSlot);
}

internal static class GlamourRestorePlanner
{
    internal const int DresserCapacity = 800;
    internal const int SheetSlotCount = 11;
    internal const int MaxPiecesPerRequest = 9;

    // The inventory snapshot supplies only occupied slots; the caller rechecks the source before restoring it.
    internal static GlamourRestoreCandidate? FindNext(IEnumerable<GlamourRestoreCandidate> stored,
        IReadOnlySet<uint> eligibleCabinetItems, IReadOnlySet<GlamourRestoreKey> blocked)
    {
        return stored.Where(candidate => IsEligible(candidate, eligibleCabinetItems, blocked))
            .OrderBy(candidate => candidate.DresserIndex).ThenBy(candidate => candidate.SheetSlot)
            .Select(candidate => (GlamourRestoreCandidate?)candidate).FirstOrDefault();
    }

    internal static IReadOnlyList<GlamourRestoreCandidate> FindBatch(IReadOnlyList<GlamourRestoreCandidate> stored,
        IReadOnlySet<uint> eligibleCabinetItems, IReadOnlySet<GlamourRestoreKey> blocked)
    {
        if (FindNext(stored, eligibleCabinetItems, blocked) is not { } first)
            return [];
        if (first.SheetSlot == null)
            return [first];

        return stored.Where(candidate => candidate.DresserIndex == first.DresserIndex &&
                candidate.DresserItemId == first.DresserItemId && candidate.SheetSlot.HasValue &&
                IsEligible(candidate, eligibleCabinetItems, blocked))
            .OrderBy(candidate => candidate.SheetSlot)
            .DistinctBy(candidate => candidate.SheetSlot)
            .Take(MaxPiecesPerRequest).ToArray();
    }

    private static bool IsEligible(GlamourRestoreCandidate candidate, IReadOnlySet<uint> eligibleCabinetItems,
        IReadOnlySet<GlamourRestoreKey> blocked) =>
        candidate.DresserIndex < DresserCapacity &&
        candidate.DresserItemId is > 0 and < StorageInventory.ItemVariantRange &&
        candidate.ItemId is > 0 and < StorageInventory.ItemVariantRange &&
        (candidate.SheetSlot is null ? candidate.ItemId == candidate.DresserItemId :
            candidate.SheetSlot is >= 0 and < SheetSlotCount) &&
        eligibleCabinetItems.Contains(candidate.ItemId) && !blocked.Contains(candidate.Key) &&
        !blocked.Contains(new(candidate.DresserIndex, candidate.DresserItemId, null));
}
