namespace LocalToolkit;

internal sealed record GlamourOutfitSet(uint OutfitItemId, IReadOnlyList<uint> ItemIds);

internal sealed record GlamourStoredOutfit(uint OutfitItemId, uint DresserIndex, IReadOnlySet<int> UnlockedSlots);

internal readonly record struct GlamourBagPiece(uint ItemId, int Container, ushort Slot);

internal readonly record struct GlamourOutfitPiece(int SheetSlot, GlamourBagPiece BagItem);

internal sealed record GlamourOutfitOperation(uint OutfitItemId, uint? DresserIndex, IReadOnlyList<GlamourOutfitPiece> Pieces);

internal static class GlamourOutfitPlanner
{
    // The caller supplies IDs with matching quality and only bag slots which passed its safety checks.
    // ItemIds retains the sheet's original slot positions, including unused zero entries.
    internal static IReadOnlyList<GlamourOutfitOperation> Plan(IEnumerable<GlamourOutfitSet> sets,
        IEnumerable<GlamourStoredOutfit> storedOutfits, IReadOnlySet<uint> standaloneItemIds,
        IEnumerable<GlamourBagPiece> safeBagPieces, int availableNewSlots = int.MaxValue,
        int maxPiecesPerOperation = 11, int minNewPieces = 1)
    {
        if (maxPiecesPerOperation <= 0)
            return [];

        var outfits = storedOutfits.GroupBy(outfit => outfit.OutfitItemId)
            .ToDictionary(group => group.Key, group => group.OrderBy(outfit => outfit.DresserIndex).ToArray());
        var bag = safeBagPieces.Where(piece => piece.ItemId != 0 && piece.Container >= 0)
            .GroupBy(piece => (piece.Container, piece.Slot))
            .Where(slot => slot.Select(piece => piece.ItemId).Distinct().Count() == 1)
            .Select(slot => slot.First())
            .Where(piece => !standaloneItemIds.Contains(piece.ItemId))
            .OrderBy(piece => piece.Container).ThenBy(piece => piece.Slot)
            .DistinctBy(piece => piece.ItemId)
            .ToDictionary(piece => piece.ItemId);

        List<GlamourOutfitOperation> operations = [];
        foreach (var set in sets.Where(set => set.OutfitItemId != 0).DistinctBy(set => set.OutfitItemId)
                     .OrderByDescending(set => outfits.ContainsKey(set.OutfitItemId)).ThenBy(set => set.OutfitItemId))
        {
            if (bag.Count == 0)
                break;
            outfits.TryGetValue(set.OutfitItemId, out var existing);
            var dresserIndex = existing?.First().DresserIndex;
            if (dresserIndex == null && availableNewSlots <= 0)
                continue;

            // Duplicate copies of an existing outfit do not justify storing another copy of a piece.
            var deposited = existing == null ? [] : existing.SelectMany(outfit => outfit.UnlockedSlots)
                .Where(slot => (uint)slot < (uint)set.ItemIds.Count).Select(slot => set.ItemIds[slot]).ToHashSet();
            List<GlamourOutfitPiece> pieces = [];
            for (var slot = 0; slot < set.ItemIds.Count && pieces.Count < maxPiecesPerOperation; ++slot)
            {
                var itemId = set.ItemIds[slot];
                if (bag.TryGetValue(itemId, out var item) && deposited.Add(itemId))
                    pieces.Add(new(slot, item));
            }
            if (pieces.Count == 0 || (dresserIndex == null && pieces.Count < minNewPieces))
                continue;

            foreach (var piece in pieces)
                bag.Remove(piece.BagItem.ItemId);
            if (dresserIndex == null)
                --availableNewSlots;
            operations.Add(new(set.OutfitItemId, dresserIndex, pieces));
        }
        return operations;
    }
}
