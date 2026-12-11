using FFXIVClientStructs.FFXIV.Client.Game;

namespace LocalToolkit;

internal sealed unsafe partial class GlamourOutfitModule
{
    private readonly HashSet<GlamourRestoreKey> blockedRestores = [];
    private PendingRestore? pendingRestore;
    private int restoredPieces;

    // False means a deposit can still proceed first to make space for restoration.
    private bool TryRequestRestore(MirageManager* mirage, InventoryManager* inventory,
        IReadOnlyList<GlamourRestoreCandidate> candidates, long now)
    {
        if (disposed || !Enabled || candidates.Count == 0 || candidates.Any(candidate =>
                !cabinetItemIds!.Contains(candidate.ItemId) || !RestorePresent(mirage, candidate)))
            return true;
        var emptySlots = inventory->GetEmptySlotsInBag();
        if (emptySlots == 0)
            return false;
        var selected = candidates.Take((int)Math.Min(emptySlots, GlamourRestorePlanner.MaxPiecesPerRequest)).ToArray();
        var first = selected[0];
        while (true)
        {
            Dictionary<uint, int> expectedQuantities = [];
            foreach (var candidate in selected)
                expectedQuantities[candidate.ItemId] = (expectedQuantities.TryGetValue(candidate.ItemId, out var expected)
                    ? expected : inventory->GetInventoryItemCount(candidate.ItemId)) + 1;
            if (SendRestore(mirage, selected))
            {
                pendingRestore = new(selected, expectedQuantities);
                replyDeadline = now + WaitForReplyMs;
                result = ProgressText() + $"等待游戏确认取出 {selected.Length} 件可收藏装备。";
                return true;
            }
            if (selected.Length == 1)
                break;

            // A false return precedes packet submission. One restricted item can cause the full batch to be rejected.
            selected = [first];
        }

        blockedRestores.Add(first.Key);
        nextRequest = now + 300;
        result = ProgressText() + "游戏暂时无法取出一件可收藏装备，继续检查其他装备。";
        log.Debug("[投影柜] 游戏拒绝取出装备 #{Item}，投影柜格 {Index}，套装位置 {Slot}。",
            first.ItemId, first.DresserIndex, first.SheetSlot?.ToString() ?? "散件");
        return true;
    }

    private void ObserveRestoreReply(PendingRestore request, long now)
    {
        var count = request.Candidates.Length;
        var index = request.Candidates[0].DresserIndex;
        if (client.IsLoggedIn)
        {
            var mirage = MirageManager.Instance();
            var inventory = InventoryManager.Instance();
            if (mirage != null && mirage->PrismBoxRequested && mirage->PrismBoxLoaded && inventory != null &&
                RestoreConfirmed(mirage, inventory, request))
            {
                pendingRestore = null;
                restoredPieces += count;
                nextRequest = now + 500;
                result = ProgressText();
                log.Information("[投影柜] 游戏已确认从投影柜格 {Index} 取出 {Count} 件可收藏装备。", index, count);
                return;
            }
        }
        if (now < replyDeadline)
            return;
        pendingRestore = null;
        log.Warning("[投影柜] 未收到投影柜格 {Index} 的 {Count} 件可收藏装备的完整取出回执。", index, count);
        Finish("未收到完整取出回执，本次打开期间已停止。");
    }

    private static bool RestoreConfirmed(MirageManager* mirage, InventoryManager* inventory, PendingRestore request)
    {
        foreach (var candidate in request.Candidates)
            if (RestorePresent(mirage, candidate))
                return false;
        foreach (var (itemId, expectedQuantity) in request.ExpectedQuantities)
            if (inventory->GetInventoryItemCount(itemId) < expectedQuantity)
                return false;
        return true;
    }

    private static bool RestorePresent(MirageManager* mirage, GlamourRestoreCandidate candidate)
    {
        var ids = mirage->PrismBoxItemIds;
        return candidate.DresserIndex < ids.Length && ids[(int)candidate.DresserIndex] == candidate.DresserItemId &&
            (candidate.SheetSlot is not { } slot || mirage->IsSetSlotUnlocked(candidate.DresserIndex, slot));
    }

    private static bool SendRestore(MirageManager* mirage, IReadOnlyList<GlamourRestoreCandidate> candidates)
    {
        if (candidates.Count is 0 or > GlamourRestorePlanner.MaxPiecesPerRequest)
            return false;
        var first = candidates[0];
        if (first.SheetSlot == null)
            return candidates.Count == 1 && mirage->RestorePrismBoxItem(first.DresserIndex);

        // The game reads a two-byte mask in sheet-slot order and accepts at most nine pieces.
        byte* mask = stackalloc byte[2] { 0, 0 };
        foreach (var candidate in candidates)
        {
            if (candidate.DresserIndex != first.DresserIndex || candidate.DresserItemId != first.DresserItemId ||
                candidate.SheetSlot is not { } slot || slot is < 0 or >= GlamourRestorePlanner.SheetSlotCount)
                return false;
            var bit = (byte)(1 << (slot % 8));
            if ((mask[slot / 8] & bit) != 0)
                return false;
            mask[slot / 8] |= bit;
        }
        return mirage->RestorePrismBoxSetItem(first.DresserIndex, mask);
    }

    private readonly record struct PendingRestore(GlamourRestoreCandidate[] Candidates, IReadOnlyDictionary<uint, int> ExpectedQuantities);
}
