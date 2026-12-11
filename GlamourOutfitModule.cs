using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using static LocalToolkit.StorageInventory;
using CabinetRow = Lumina.Excel.Sheets.Cabinet;

namespace LocalToolkit;

internal sealed unsafe partial class GlamourOutfitModule : IDisposable
{
    private const string DresserAddon = "MiragePrismPrismBox";
    private const int PrismItemId = 21800;
    private const int MaxRequestPieces = 9;
    private const int WaitForReplyMs = 15_000;
    private const uint QualityOffset = 1_000_000;
    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly string[] BusyAddons =
        ["ContextMenu", "SelectYesno", "SelectOk", "MiragePrismRemove", "MiragePrismPrismSetConvert",
            "MiragePrismPrismSetConvertC", "MiragePrismMiragePlate", "Cabinet"];

    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IGameGui gui;
    private readonly IClientState client;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Action<string>? print;
    private Dictionary<uint, GlamourOutfitSet>? catalog;
    private HashSet<uint>? outfitPieceIds;
    private HashSet<uint>? cabinetItemIds;
    private GlamourOutfitOperation? pending;
    private long replyDeadline;
    private long nextPoll;
    private long nextRequest;
    private nint openDresser;
    private bool passFinished;
    private int depositedPieces;
    private volatile bool disposed;
    private volatile string result = "打开投影柜后检查套装和可收藏装备。";

    internal GlamourOutfitModule(ToolboxPreferences preferences, IFramework framework, IGameGui gui, IClientState client,
        IDataManager data, IPluginLog log, Action<string>? print = null)
    {
        this.preferences = preferences;
        this.framework = framework;
        this.gui = gui;
        this.client = client;
        this.data = data;
        this.log = log;
        this.print = print;
        framework.Update += Update;
        log.Information("[投影柜] 套装收纳和收藏柜物品取出已就绪，自动整理{State}。", Enabled ? "已启用" : "已关闭");
    }

    internal bool Enabled => preferences.Current.AutoStoreGlamourOutfits;
    internal string Status => Enabled ? result : "自动整理已关闭。";

    internal void SetEnabled(bool enabled) => preferences.Update(configuration => configuration.AutoStoreGlamourOutfits = enabled);

    private void Update(IFramework _)
    {
        var enabled = Enabled;
        if (disposed || (!enabled && pending == null && pendingRestore == null && openDresser == 0))
            return;

        var now = Environment.TickCount64;
        if (now < nextPoll)
            return;
        nextPoll = now + 150;

        try
        {
            var addon = gui.GetAddonByName(DresserAddon);
            var visible = enabled && client.IsLoggedIn && !addon.IsNull && addon.IsVisible ? addon.Address : 0;
            if (visible != openDresser)
            {
                openDresser = visible;
                passFinished = false;
                depositedPieces = 0;
                restoredPieces = 0;
                blockedRestores.Clear();
                nextRequest = now + 600;
                if (visible != 0)
                {
                    result = "正在检查投影柜和背包。";
                    print?.Invoke($"[自用工具箱·投影柜] {result}");
                }
                else if (pending == null && pendingRestore == null)
                {
                    result = "打开投影柜后检查套装和可收藏装备。";
                }
            }
            if (pending is { } operation)
            {
                ObserveReply(operation, now);
                return;
            }
            if (pendingRestore is { } restore)
            {
                ObserveRestoreReply(restore, now);
                return;
            }
            if (visible == 0 || passFinished || now < nextRequest || !addon.IsReady)
                return;

            var mirage = MirageManager.Instance();
            var inventory = InventoryManager.Instance();
            var dresser = AgentMiragePrismPrismBox.Instance();
            if (mirage == null || inventory == null || !mirage->PrismBoxRequested || !mirage->PrismBoxLoaded ||
                dresser == null || dresser->Data == null || !dresser->IsDataLoaded || dresser->AddonId != addon.Id)
                return;
            if (mirage->IsApplyingGlamourPlate || BusyAddons.Any(name => gui.GetAddonByName(name).IsVisible))
                return;
            if (MirageManager.MemberFunctionPointers.StoreNewOutfit == null ||
                MirageManager.MemberFunctionPointers.StoreExistingOutfit == null ||
                MirageManager.MemberFunctionPointers.RestorePrismBoxItem == null ||
                MirageManager.MemberFunctionPointers.RestorePrismBoxSetItem == null ||
                MirageManager.MemberFunctionPointers.IsSetSlotUnlocked == null)
            {
                Finish("当前客户端的投影柜整理接口不可用。");
                return;
            }

            CheckAndRequest(mirage, inventory, now);
        }
        catch (Exception error)
        {
            pending = null;
            pendingRestore = null;
            Finish("自动整理已停止，请查看卫月日志。");
            log.Warning(error, "[投影柜] 自动整理时出错。");
        }
    }

    private void CheckAndRequest(MirageManager* mirage, InventoryManager* inventory, long now)
    {
        LoadCatalog();
        var (outfits, alreadyStored, freeSlots, restorable) = ReadDresser(mirage);
        var restore = GlamourRestorePlanner.FindBatch(restorable, cabinetItemIds!, blockedRestores);
        if (restore.Count != 0 && TryRequestRestore(mirage, inventory, restore, now))
            return;
        var restoreStatus = restore.Count != 0 ? "背包已满，暂时无法取出可收藏装备。" : blockedRestores.Count != 0
            ? $"有 {blockedRestores.Count} 件可收藏装备暂时无法取出。" : restoredPieces == 0
                ? "没有可自动取出的收藏柜装备。" : string.Empty;

        var gearsets = RaptureGearsetModule.Instance();
        if (gearsets == null)
            return;
        var savedGear = GetRegisteredGear(gearsets);
        if (!TryReadBags(inventory, savedGear, out var bag))
            return;
        var prisms = inventory->GetInventoryItemCount(PrismItemId);
        if (prisms <= 0)
        {
            Finish(restoreStatus + "背包中没有幻象棱晶。");
            return;
        }

        var candidates = MatchQuality(bag, outfits, alreadyStored);
        var operation = GlamourOutfitPlanner.Plan(candidates, outfits, alreadyStored, bag, freeSlots,
            Math.Min(prisms, MaxRequestPieces)).FirstOrDefault();
        if (operation == null)
        {
            Finish(restoreStatus + (freeSlots == 0 ? "投影柜已满，没有可补齐的套装装备。" : "没有可自动收纳的套装装备。"));
            return;
        }

        // Recheck the selected slots and the exact destination right before sending the native request.
        foreach (var piece in operation.Pieces)
        {
            var site = piece.BagItem;
            var item = inventory->GetInventorySlot((InventoryType)site.Container, site.Slot);
            if (!CanStore(item, savedGear, cabinetItemIds!) || BagItemId(item) != site.ItemId)
                return;
        }
        if (disposed || !Enabled || !DestinationMatches(mirage, operation))
            return;

        if (!Send(mirage, operation))
        {
            log.Warning("[投影柜] 游戏拒绝套装收纳请求，套装 #{Outfit}。", operation.OutfitItemId);
            Finish("游戏拒绝了本次收纳，本次打开期间已停止。");
            return;
        }

        pending = operation;
        replyDeadline = now + WaitForReplyMs;
        result = $"等待游戏确认 {operation.Pieces.Count} 件装备的收纳。";
    }

    private void ObserveReply(GlamourOutfitOperation operation, long now)
    {
        if (client.IsLoggedIn)
        {
            var mirage = MirageManager.Instance();
            var inventory = InventoryManager.Instance();
            if (mirage != null && mirage->PrismBoxRequested && mirage->PrismBoxLoaded && inventory != null &&
                FindCompletedOutfit(mirage, operation) && BagSlotsChanged(inventory, operation))
            {
                pending = null;
                depositedPieces += operation.Pieces.Count;
                nextRequest = now + 500;
                result = ProgressText();
                log.Information("[投影柜] 游戏已确认{Mode} #{Outfit}，存入 {Count} 件。",
                    operation.DresserIndex.HasValue ? "补齐套装" : "新建套装", operation.OutfitItemId, operation.Pieces.Count);
                return;
            }
        }
        if (now < replyDeadline)
            return;

        pending = null;
        log.Warning("[投影柜] 未收到套装 #{Outfit} 的完整收纳回执。", operation.OutfitItemId);
        Finish("未收到完整收纳回执，本次打开期间已停止。");
    }

    private void Finish(string message)
    {
        passFinished = true;
        result = ProgressText() + message;
        print?.Invoke($"[自用工具箱·投影柜] {result}");
    }

    private string ProgressText() => (restoredPieces == 0 ? "" : $"已取出 {restoredPieces} 件可收藏装备。") +
        (depositedPieces == 0 ? "" : $"已收纳 {depositedPieces} 件套装装备。");

    private void LoadCatalog()
    {
        if (catalog != null)
            return;
        var sets = new Dictionary<uint, GlamourOutfitSet>();
        var pieces = new HashSet<uint>();
        foreach (var row in data.GetExcelSheet<MirageStoreSetItem>())
        {
            uint[] ids = [row.MainHand.RowId, row.OffHand.RowId, row.Head.RowId, row.Body.RowId,
                row.Hands.RowId, row.Legs.RowId, row.Feet.RowId, row.Earrings.RowId, row.Necklace.RowId,
                row.Bracelets.RowId, row.Ring.RowId];
            if (row.RowId == 0 || row.RowId >= ItemVariantRange || !ids.Any(id => id != 0))
                continue;
            sets.Add(row.RowId, new(row.RowId, ids));
            foreach (var id in ids.Where(id => id != 0))
                pieces.Add(id);
        }
        if (sets.Count == 0)
            throw new InvalidOperationException("投影套装资料未能读取。");
        var cabinetItems = CabinetItemIds(data.GetExcelSheet<CabinetRow>());
        if (cabinetItems.Count == 0)
            throw new InvalidOperationException("收藏柜资料未能读取。");
        cabinetItemIds = cabinetItems;
        outfitPieceIds = pieces;
        catalog = sets;
    }

    private bool TryReadBags(InventoryManager* inventory, HashSet<uint> registered, out List<GlamourBagPiece> bag)
    {
        bag = [];
        foreach (var kind in Bags)
        {
            var container = inventory->GetInventoryContainer(kind);
            if (container == null || !container->IsLoaded || container->Size is <= 0 or > ushort.MaxValue)
                return false;
            for (var slot = 0; slot < container->Size; ++slot)
            {
                var item = container->GetInventorySlot(slot);
                if (item != null && outfitPieceIds!.Contains(item->ItemId) && CanStore(item, registered, cabinetItemIds!))
                    bag.Add(new(BagItemId(item), (int)kind, (ushort)slot));
            }
        }
        return true;
    }

    private static bool CanStore(InventoryItem* item, HashSet<uint> registered, IReadOnlySet<uint> cabinetItems)
    {
        if (item == null || item->IsSymbolic || item->ItemId is 0 or >= ItemVariantRange ||
            item->Quantity != 1 || item->Condition < 30_000 || item->GlamourId != 0 ||
            (item->Flags & ~InventoryItem.ItemFlags.HighQuality) != 0 || registered.Contains(item->ItemId))
            return false;
        return !cabinetItems.Contains(BagItemId(item)) && !HasDyeOrMateria(item);
    }

    private static uint BagItemId(InventoryItem* item) =>
        item->ItemId + ((item->Flags & InventoryItem.ItemFlags.HighQuality) != 0 ? QualityOffset : 0);

    private (List<GlamourStoredOutfit> Outfits, HashSet<uint> Stored, int FreeSlots,
        List<GlamourRestoreCandidate> Restorable) ReadDresser(MirageManager* mirage)
    {
        List<GlamourStoredOutfit> outfits = [];
        var stored = new HashSet<uint>();
        List<GlamourRestoreCandidate> restorable = [];
        var freeSlots = 0;
        var ids = mirage->PrismBoxItemIds;
        for (var index = 0; index < ids.Length; ++index)
        {
            var encoded = ids[index];
            if (encoded == 0)
            {
                ++freeSlots;
                continue;
            }
            var id = encoded % ItemVariantRange;
            if (!catalog!.TryGetValue(id, out var set))
            {
                RecordStored(stored, id);
                if (cabinetItemIds!.Contains(encoded))
                    restorable.Add(new((uint)index, encoded, null, encoded));
                continue;
            }
            HashSet<int> unlocked = [];
            for (var slot = 0; slot < set.ItemIds.Count; ++slot)
            {
                var pieceId = set.ItemIds[slot];
                if (pieceId != 0 && mirage->IsSetSlotUnlocked((uint)index, slot))
                {
                    unlocked.Add(slot);
                    RecordStored(stored, pieceId);
                    if (encoded == set.OutfitItemId && cabinetItemIds!.Contains(pieceId))
                        restorable.Add(new((uint)index, encoded, slot, pieceId));
                }
            }
            outfits.Add(new(encoded, (uint)index, unlocked));
        }
        return (outfits, stored, freeSlots, restorable);
    }

    private static void RecordStored(HashSet<uint> stored, uint id)
    {
        if (id == 0)
            return;
        stored.Add(id);
        stored.Add(id + QualityOffset);
    }

    private IEnumerable<GlamourOutfitSet> MatchQuality(List<GlamourBagPiece> bag, List<GlamourStoredOutfit> outfits,
        HashSet<uint> alreadyStored)
    {
        var available = bag.Select(piece => piece.ItemId).Where(id => !alreadyStored.Contains(id)).ToHashSet();
        var existing = outfits.ToLookup(outfit => outfit.OutfitItemId % ItemVariantRange, outfit => outfit.OutfitItemId);
        foreach (var set in catalog!.Values)
        {
            if (existing.Contains(set.OutfitItemId))
            {
                foreach (var id in existing[set.OutfitItemId].Distinct())
                {
                    if (id == set.OutfitItemId)
                        yield return set;
                    else if (id == set.OutfitItemId + QualityOffset)
                        yield return HighQuality(set);
                }
                continue;
            }
            var normal = set.ItemIds.Count(id => available.Contains(id));
            var high = set.ItemIds.Count(id => id != 0 && available.Contains(id + QualityOffset));
            if (high > normal)
                yield return HighQuality(set);
            else if (normal > 0)
                yield return set;
        }
    }

    private static GlamourOutfitSet HighQuality(GlamourOutfitSet set) =>
        new(set.OutfitItemId + QualityOffset, set.ItemIds.Select(id => id == 0 ? 0 : id + QualityOffset).ToArray());

    private static bool DestinationMatches(MirageManager* mirage, GlamourOutfitOperation operation)
    {
        var ids = mirage->PrismBoxItemIds;
        if (operation.DresserIndex is not { } existing)
        {
            foreach (var id in ids)
                if (id != 0 && id % ItemVariantRange == operation.OutfitItemId % ItemVariantRange)
                    return false;
            return ids.Contains(0U);
        }
        return existing < ids.Length && ids[(int)existing] == operation.OutfitItemId &&
            !operation.Pieces.Any(piece => mirage->IsSetSlotUnlocked(existing, piece.SheetSlot));
    }

    private static bool Send(MirageManager* mirage, GlamourOutfitOperation operation)
    {
        // The CN game packs selected inventory positions in sheet order. The request has nine entries,
        // even though the outfit sheet itself contains eleven possible slots.
        Span<InventoryType> containers = stackalloc InventoryType[MaxRequestPieces];
        Span<ushort> slots = stackalloc ushort[MaxRequestPieces];
        containers.Fill(InventoryType.Invalid);
        slots.Clear();
        for (var index = 0; index < operation.Pieces.Count; ++index)
        {
            var item = operation.Pieces[index].BagItem;
            containers[index] = (InventoryType)item.Container;
            slots[index] = item.Slot;
        }
        fixed (InventoryType* containerPtr = containers)
        fixed (ushort* slotPtr = slots)
            return operation.DresserIndex is { } existing
                ? mirage->StoreExistingOutfit(existing, containerPtr, slotPtr)
                : mirage->StoreNewOutfit(operation.OutfitItemId, containerPtr, slotPtr);
    }

    private static bool FindCompletedOutfit(MirageManager* mirage, GlamourOutfitOperation operation)
    {
        var ids = mirage->PrismBoxItemIds;
        if (operation.DresserIndex is { } existing)
            return existing < ids.Length && ids[(int)existing] == operation.OutfitItemId && HasAllPieces(mirage, existing, operation);
        for (var index = 0; index < ids.Length; ++index)
            if (ids[index] == operation.OutfitItemId && HasAllPieces(mirage, (uint)index, operation))
                return true;
        return false;
    }

    private static bool HasAllPieces(MirageManager* mirage, uint index, GlamourOutfitOperation operation) =>
        operation.Pieces.All(piece => mirage->IsSetSlotUnlocked(index, piece.SheetSlot));

    private static bool BagSlotsChanged(InventoryManager* inventory, GlamourOutfitOperation operation)
    {
        foreach (var piece in operation.Pieces)
        {
            var site = piece.BagItem;
            var container = inventory->GetInventoryContainer((InventoryType)site.Container);
            if (container == null || !container->IsLoaded || container->Size <= site.Slot)
                return false;
            var item = container->GetInventorySlot(site.Slot);
            if (item == null || (item->ItemId != 0 && BagItemId(item) == site.ItemId))
                return false;
        }
        return true;
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
    }
}
