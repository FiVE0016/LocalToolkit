using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using CabinetRow = Lumina.Excel.Sheets.Cabinet;

namespace LocalToolkit;

internal sealed unsafe class CabinetAutoStore : IDisposable
{
    private const string CabinetAddon = "Cabinet";
    private const int ReplyTimeout = 15_000;
    private static readonly InventoryType[] Sources =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings, InventoryType.EquippedItems,
    ];

    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IGameGui gui;
    private readonly IClientState client;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Action<string>? print;
    private HashSet<uint>? cabinetItemIds;
    private nint openCabinet;
    private long nextPoll;
    private long nextRequest;
    private PendingStorage? pending;
    private bool finished;
    private int storedCount;
    private volatile bool disposed;
    private volatile string result = "打开收藏柜后检查背包和兵装库。";

    internal CabinetAutoStore(ToolboxPreferences preferences, IFramework framework, IGameGui gui, IClientState client,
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
        log.Information("[收藏柜] 自动收藏模块已就绪，开关{State}。", Enabled ? "已启用" : "已关闭");
    }

    internal bool Enabled => preferences.Current.AutoStoreCabinetItems;
    internal bool IncludeModified => preferences.Current.AutoStoreModifiedCabinetItems;
    internal string Status => Enabled ? result : "自动收藏已关闭。";

    internal void SetEnabled(bool enabled) =>
        preferences.Update(configuration => configuration.AutoStoreCabinetItems = enabled);

    internal void SetIncludeModified(bool enabled) =>
        preferences.Update(configuration => configuration.AutoStoreModifiedCabinetItems = enabled);

    private void Update(IFramework _)
    {
        var enabled = Enabled;
        if (disposed || (!enabled && pending == null && openCabinet == 0))
            return;
        var now = Environment.TickCount64;
        if (now < nextPoll)
            return;
        nextPoll = now + 150;

        try
        {
            var addon = gui.GetAddonByName(CabinetAddon);
            var agent = client.IsLoggedIn ? AgentCabinet.Instance() : null;
            // Mode 2 is the armoire picker inside glamour plates. It is not a visit to the cabinet.
            var visible = enabled && addon.IsVisible && agent != null && agent->OpenMode == 0 && agent->AddonId == addon.Id
                ? addon.Address : 0;
            if (visible != openCabinet)
            {
                openCabinet = visible;
                nextRequest = now + 600;
                finished = false;
                storedCount = 0;
                if (visible != 0)
                {
                    result = "正在检查收藏柜、背包和兵装库。";
                    print?.Invoke($"[自用工具箱·收藏柜] {result}");
                }
                else if (pending == null)
                {
                    result = "打开收藏柜后检查背包和兵装库。";
                }
            }

            if (pending is { } request)
            {
                ObserveReply(request, now, agent);
                return;
            }
            if (visible == 0 || finished || now < nextRequest || !addon.IsReady || agent->PendingUpdate ||
                agent->ConfirmationAddonId != 0 || gui.GetAddonByName("SelectYesno").IsVisible ||
                gui.GetAddonByName("ContextMenu").IsVisible)
                return;
            if (Cabinet.MemberFunctionPointers.StoreCabinetItem == null || Cabinet.MemberFunctionPointers.IsItemInCabinet == null)
            {
                Finish("当前客户端的收藏柜接口不可用。");
                return;
            }
            var ui = UIState.Instance();
            var inventory = InventoryManager.Instance();
            var gearsets = RaptureGearsetModule.Instance();
            if (ui == null || !ui->Cabinet.IsCabinetLoaded() || inventory == null || gearsets == null ||
                agent->Items == null || agent->ItemCount == 0)
                return;
            SubmitNext(&ui->Cabinet, agent, inventory, gearsets, now);
        }
        catch (Exception error)
        {
            pending = null;
            Finish("自动收藏已停止，请查看卫月日志。");
            log.Warning(error, "[收藏柜] 自动收藏时出错。");
        }
    }

    private void SubmitNext(Cabinet* cabinet, AgentCabinet* agent, InventoryManager* inventory,
        RaptureGearsetModule* gearsets, long now)
    {
        var sheet = data.GetExcelSheet<CabinetRow>();
        cabinetItemIds ??= StorageInventory.CabinetItemIds(sheet);
        if (agent->ItemCount > sheet.Count || cabinetItemIds.Count == 0)
        {
            Finish("收藏柜资料与当前客户端不匹配。");
            return;
        }

        var registered = StorageInventory.GetRegisteredGear(gearsets);
        var includeModified = IncludeModified;
        if (!TryReadCopies(inventory, registered, includeModified, out var copies))
            return;

        var skipped = 0;
        for (var index = 0; index < agent->ItemCount; ++index)
        {
            var entry = agent->Items[index];
            var rowId = entry.Id;
            if (entry.Row == 0 || !sheet.TryGetRow(rowId, out var row) ||
                !copies.TryGetValue(row.Item.RowId, out var owned) || cabinet->IsItemInCabinet(rowId))
                continue;
            if (!owned.AllSafe)
            {
                ++skipped;
                continue;
            }
            if (!Enabled || disposed || includeModified != IncludeModified)
                return;

            if (!cabinet->StoreCabinetItem(rowId))
            {
                Finish("游戏拒绝了收藏请求，本次打开期间已停止。");
                log.Warning("[收藏柜] 游戏拒绝收藏条目 #{CabinetRow}。", rowId);
                return;
            }
            pending = new(rowId, row.Item.RowId, owned.Quantity, now + ReplyTimeout, openCabinet);
            result = "等待游戏确认收藏。";
            return;
        }
        Finish(skipped == 0 ? "没有可自动收藏的新物品。" : $"已跳过 {skipped} 种需要保护或修理的物品。");
    }

    private void ObserveReply(PendingStorage request, long now, AgentCabinet* agent)
    {
        if (client.IsLoggedIn)
        {
            var ui = UIState.Instance();
            var inventory = InventoryManager.Instance();
            if (ui != null && ui->Cabinet.IsCabinetLoaded() && inventory != null &&
                ui->Cabinet.IsItemInCabinet(request.CabinetRowId) &&
                TryReadCopies(inventory, [], includeModified: true, out var copies) &&
                copies.GetValueOrDefault(request.ItemId).Quantity < request.BeforeQuantity)
            {
                pending = null;
                if (openCabinet != 0 && openCabinet == request.Addon)
                {
                    ++storedCount;
                    result = $"已自动收藏 {storedCount} 件物品。";
                    if (agent != null && agent->ConfirmationAddonId == 0)
                        agent->PendingUpdate = true;
                }
                nextRequest = now + 400;
                log.Information("[收藏柜] 游戏已确认收藏条目 #{CabinetRow}。", request.CabinetRowId);
                return;
            }
        }
        if (now < request.Deadline)
            return;
        pending = null;
        Finish("未收到完整收藏回执，本次打开期间已停止。");
        log.Warning("[收藏柜] 未收到收藏条目 #{CabinetRow} 的完整回执。", request.CabinetRowId);
    }

    private bool TryReadCopies(InventoryManager* inventory, HashSet<uint> registered, bool includeModified,
        out Dictionary<uint, StoredItemCopies> copies)
    {
        copies = [];
        foreach (var source in Sources)
        {
            var container = inventory->GetInventoryContainer(source);
            if (container == null || !container->IsLoaded || container->Size is < 0 or > ushort.MaxValue)
                return false;
            for (var index = 0; index < container->Size; ++index)
            {
                var item = container->GetInventorySlot(index);
                if (item == null || item->Quantity == 0)
                    continue;
                var id = (item->IsSymbolic ? item->GetBaseItemId() : item->ItemId) % StorageInventory.ItemVariantRange;
                if (!cabinetItemIds!.Contains(id))
                    continue;
                var safe = source != InventoryType.EquippedItems && !registered.Contains(id) && CanStore(item, includeModified);
                // The game's action takes only the row ID. Protect the item when any possible copy is unsafe.
                copies[id] = copies.TryGetValue(id, out var known)
                    ? new(known.Quantity + item->Quantity, known.AllSafe && safe)
                    : new(item->Quantity, safe);
            }
        }
        return true;
    }

    private static bool CanStore(InventoryItem* item, bool includeModified)
    {
        // The cabinet matches the sheet's unencoded item ID. HQ and collectable variants cannot be submitted.
        if (item->IsSymbolic || item->Condition < 30_000 || (item->Flags & ~InventoryItem.ItemFlags.CompanyCrestApplied) != 0)
            return false;
        return includeModified || (item->Flags == 0 && item->GlamourId == 0 && item->SpiritbondOrCollectability == 0 &&
            !StorageInventory.HasDyeOrMateria(item));
    }

    private void Finish(string message)
    {
        finished = true;
        result = storedCount == 0 ? message : $"已自动收藏 {storedCount} 件物品。{message}";
        print?.Invoke($"[自用工具箱·收藏柜] {result}");
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
    }

    private readonly record struct StoredItemCopies(int Quantity, bool AllSafe);
    private readonly record struct PendingStorage(uint CabinetRowId, uint ItemId, int BeforeQuantity, long Deadline, nint Addon);
}
