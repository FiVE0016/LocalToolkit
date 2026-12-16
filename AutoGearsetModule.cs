using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using static LocalToolkit.AutoGearsetPlan;

namespace LocalToolkit;

internal sealed unsafe partial class AutoGearsetModule : IDisposable
{
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly IGameInteropProvider interop;
    private readonly IDataManager data;
    private readonly IGameGui gameGui;
    private Hook<RaptureGearsetModule.Delegates.EquipGearset>? hook;
    private ExcelSheet<Item>? items;
    private volatile bool armed, disposed;
    private bool failed;
    private ulong playerId;
    private uint zone;
    private Request? pending;
    internal string Status { get; private set; } = "等待下一次成功切换套装。";

    private sealed class Request(int index, long now)
    {
        internal readonly int Index = index;
        internal readonly long Started = now;
        internal long Earliest = now + 650;
        internal readonly uint[] Saved = new uint[Count], Live = new uint[Count];
        internal byte Job, Plate, Banner;
        internal byte[]? SetName;
        internal uint[]? Initial;
        internal AutoGearsetPlan? Plan;
        internal int WaitingFor = -1, Changed;
        internal uint Previous;
        internal long Sent, StableSince;
        internal readonly GearDetails[] Worn = new GearDetails[Count], Before = new GearDetails[Count];
        internal GearView View, RegisteredView;
        internal int Attempts;
        internal long LastSave;
        internal bool ChangedSinceSave;
    }

    internal AutoGearsetModule(ToolboxPreferences preferences, IFramework framework, IClientState client,
        ICondition condition, IObjectTable objects, IPluginLog log, IGameInteropProvider interop, IDataManager data, IGameGui gameGui)
    {
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.log = log;
        this.interop = interop;
        this.data = data;
        this.gameGui = gameGui;
        framework.Update += Update;
    }

    // A successful equip is an explicit event. Loading the plugin, logging in, sorting sets or
    // just changing the selected index must not write to a gearset.
    private int OnEquip(RaptureGearsetModule* module, int index, byte plate)
    {
        var result = hook!.OriginalDisposeSafe(module, index, plate);
        RecordSwitch(result, index);
        return result;
    }

    private void RecordSwitch(int result, int index)
    {
        if (!armed || disposed) return;
        // A later request invalidates the earlier one, even if the later switch failed.
        Interlocked.Exchange(ref pending, result == 0 && index is >= 0 and < 100
            ? new Request(index, Environment.TickCount64) : null);
    }

    private void Listen()
    {
        if (hook == null)
        {
            if (RaptureGearsetModule.Addresses.EquipGearset.Value == 0 ||
                RaptureGearsetModule.MemberFunctionPointers.GetGearset == null ||
                AgentGearSet.MemberFunctionPointers.UpdateGearset == null ||
                RecommendEquipModule.MemberFunctionPointers.SetupForClassJob == null ||
                InventoryManager.MemberFunctionPointers.GetInventoryContainer == null ||
                InventoryManager.MemberFunctionPointers.CanEquip == null ||
                InventoryManager.MemberFunctionPointers.MoveItemSlot == null)
                throw new InvalidOperationException("装备接口不可用");
            hook = interop.HookFromAddress<RaptureGearsetModule.Delegates.EquipGearset>(
                RaptureGearsetModule.Addresses.EquipGearset.Value, OnEquip);
            hook.Enable();
            log.Information("[自动最强装备] 已接入套装切换和游戏套装更新接口。");
        }
    }

    private void Update(IFramework _)
    {
        if (disposed || failed || framework.IsFrameworkUnloading) return;
        try
        {
            if (!preferences.Current.AutoBestGearset || !client.IsLoggedIn || client.IsPvP ||
                condition[ConditionFlag.InCombat] || condition[ConditionFlag.BetweenAreas] ||
                condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.LoggingOut] ||
                objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
            {
                armed = false;
                pending = null;
                Status = "等待下一次成功切换套装。";
                return;
            }
            Listen();
            if (!armed || zone != client.TerritoryType || playerId != player.GameObjectId)
            {
                pending = null;
                zone = client.TerritoryType;
                playerId = player.GameObjectId;
                armed = true;
            }
            if (Volatile.Read(ref pending) is not { } work) return;
            var now = Environment.TickCount64;
            if (now - work.Started > 15_000)
            {
                Finish(work, "确认超时，未确认套装更新。");
                return;
            }
            if (now < work.Earliest) return;
            work.Earliest = now + 80;
            if (Busy(condition))
            {
                Finish(work, "角色无法更换装备，已停止。");
                return;
            }
            Step(work, player.ClassJob.RowId, (Character*)player.Address, now);
        }
        catch (Exception ex)
        {
            armed = false;
            pending = null;
            failed = true;
            Status = "自动换装已暂停，请查看卫月日志。";
            log.Warning("[自动最强装备] 已暂停。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    internal static bool Busy(ICondition c) =>
        c[ConditionFlag.Casting] || c[ConditionFlag.Mounted] || c[ConditionFlag.RidingPillion] ||
        c[ConditionFlag.Occupied] || c[ConditionFlag.OccupiedInEvent] || c[ConditionFlag.OccupiedInQuestEvent] ||
        c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] ||
        c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.TradeOpen] || c[ConditionFlag.Crafting] ||
        c[ConditionFlag.Gathering] || c[ConditionFlag.MeldingMateria] || c[ConditionFlag.Occupied39];

    private void Step(Request r, uint job, Character* player, long now)
    {
        var sets = RaptureGearsetModule.Instance();
        var inv = InventoryManager.Instance();
        var rec = RecommendEquipModule.Instance();
        if (sets == null || inv == null || rec == null) return;
        if (sets->CurrentGearsetIndex != r.Index || r.Index >= sets->Entries.Length)
        {
            Finish(r, "当前套装已变更，已停止。");
            return;
        }
        var entry = sets->GetGearset(r.Index);
        const RaptureGearsetModule.GearsetFlag exists = RaptureGearsetModule.GearsetFlag.Exists;
        if (entry == null || entry->Id != r.Index || (entry->Flags & exists) == 0 || entry->ClassJob == 0 ||
            (entry->Flags & RaptureGearsetModule.GearsetFlag.MainHandMissing) != 0 ||
            job != entry->ClassJob || r.Job != 0 && (entry->ClassJob != r.Job || entry->GlamourSetLink != r.Plate))
        {
            if (r.Job == 0 && now - r.Started < 2_000) return;
            Finish(r, "职业或套装不一致，已停止。");
            return;
        }
        if (rec->IsUpdating || inv->TradeIsSyncPending) return;
        foreach (ref var op in inv->PendingOperations)
            if (!op.IsEmpty && (op.SourceInventoryType == InventoryType.EquippedItems ||
                op.DestinationInventoryType == InventoryType.EquippedItems)) return;

        var equipped = inv->GetInventoryContainer(InventoryType.EquippedItems);
        if (equipped == null || !equipped->IsLoaded || equipped->Size < Count) return;
        var view = GearView.Current(player);
        var changed = r.View != view;
        r.View = view;
        for (var i = 0; i < Count; i++)
        {
            var item = equipped->GetInventorySlot(i);
            if (item == null || item->IsSymbolic) return;
            r.Live[i] = Id(item);
            var details = GearDetails.Worn(item, r.Live[i]);
            changed |= details != r.Worn[i];
            r.Worn[i] = details;
        }
        if (r.Live[0] == 0) return;
        if (changed) r.StableSince = now;
        if (r.Attempts != 0)
        {
            r.ChangedSinceSave |= changed;
            VerifySave(r, entry, now);
            return;
        }

        if (r.Initial == null)
        {
            r.Job = entry->ClassJob;
            r.Plate = entry->GlamourSetLink;
            r.RegisteredView = GearView.Saved(entry);
            for (var i = 0; i < Count; i++)
            {
                r.Before[i] = GearDetails.Registered(ref entry->Items[i]);
                r.Saved[i] = r.Before[i].Id;
            }
            if (r.Saved[0] != r.Live[0] || r.Saved[13] != r.Live[13]) return;
            r.Initial = (uint[])r.Live.Clone();
            r.SetName = entry->Name.ToArray();
            r.Banner = entry->BannerIndex;
            Status = "正在核对当前职业的最强装备。";
            if (!rec->SetupForClassJob(r.Job)) Finish(r, "未能取得最强装备推荐。");
            r.Earliest = now + 250;
            return;
        }

        if (!OriginalSet(r, entry))
        {
            Finish(r, "套装记录已变更，未覆盖。");
            return;
        }
        if (r.Plan == null)
        {
            if (rec->ClassJob != r.Job || rec->IsSetupForDifferentClassJob ||
                !r.Live.AsSpan().SequenceEqual(r.Initial))
            {
                Finish(r, "推荐职业或穿戴状态变化，已停止。");
                return;
            }
            r.Plan = Recommend(inv, rec, r.Live);
        }
        if (r.WaitingFor >= 0)
        {
            if (r.Live[r.WaitingFor] == r.Previous)
            {
                if (now - r.Sent > 2_500) Finish(r, "装备未生效，未更新套装。");
                return;
            }
            r.WaitingFor = -1;
            r.Changed++;
        }
        var slot = r.Plan.Next(r.Live, r.Saved);
        if (slot == -2)
        {
            Finish(r, "装备不齐或穿戴状态变化，未更新套装。");
            return;
        }
        if (disposed || !preferences.Current.AutoBestGearset || Volatile.Read(ref pending) != r) return;
        if (slot < 0)
        {
            SyncSet(r, entry, now);
            return;
        }

        var chest = Chest(slot);
        var from = r.Plan.Sources[slot];
        var source = inv->GetInventoryContainer(chest);
        if (source == null || !source->IsLoaded || from < 0 || from >= source->Size) return;
        var piece = source->GetInventorySlot(from);
        if (piece == null || piece->IsSymbolic || piece->Container != chest || piece->Slot != from ||
            piece->Condition == 0 || Id(piece) != r.Plan.Target[slot])
        {
            Finish(r, "兵装库内容变更，未更新套装。");
            return;
        }
        // Ask the game to equip exactly one verified Armoury Chest item. Never execute an
        // expanded recommendation list that another plugin could have populated from bags.
        r.WaitingFor = slot;
        r.Previous = r.Live[slot];
        r.Plan.Expected[slot] = r.Plan.Target[slot];
        r.Sent = now;
        r.Earliest = now + 250;
        Status = "正在逐件确认装备，完成后更新套装。";
        inv->MoveItemSlot(chest, (ushort)from, InventoryType.EquippedItems, (ushort)slot, true);
    }

    private static uint Id(InventoryItem* item) => item->ItemId == 0 || item->Quantity == 0 ? 0 :
        item->ItemId + ((item->Flags & InventoryItem.ItemFlags.HighQuality) != 0 ? Hq : 0u);

    private AutoGearsetPlan Recommend(InventoryManager* inv, RecommendEquipModule* rec, uint[] equipped)
    {
        items ??= data.GetExcelSheet<Item>();
        var levels = new uint[Count];
        for (var i = 0; i < Count; i++)
            if (equipped[i] != 0) levels[i] = items.GetRow(equipped[i] % Hq).LevelItem.RowId;
        var plan = new AutoGearsetPlan(equipped, levels);
        for (var slot = 0; slot < Count; slot++)
        {
            var chest = Chest(slot);
            if (slot == 1 && items.GetRow(plan.Target[0] % Hq).EquipSlotCategory.Value.OffHand < 0)
                continue;
            var candidate = rec->RecommendedItems[slot].Value;
            if (chest == default || candidate == null || candidate->Container == InventoryType.EquippedItems) continue;
            var source = inv->GetInventoryContainer(chest);
            if (source == null || !source->IsLoaded) continue;
            // Extended searches can return a normal inventory item. Restrict this slot's
            // fallback to the corresponding chest and ask the game about equip eligibility.
            var expanded = candidate->Container is InventoryType.Inventory1 or InventoryType.Inventory2
                or InventoryType.Inventory3 or InventoryType.Inventory4;
            if (!expanded && candidate->Container != chest) continue;
            for (var j = 0; j < source->Size; j++)
            {
                if (!expanded && j != candidate->Slot) continue;
                var piece = source->GetInventorySlot(j);
                if (piece == null || piece->IsSymbolic || piece->Container != chest || piece->Slot != j ||
                    piece->Condition == 0 || Id(piece) == 0 || !expanded && Id(piece) != Id(candidate)) continue;
                var id = Id(piece);
                if (InventoryManager.CanEquip(id % Hq, rec->Race, rec->Sex, rec->Level, rec->ClassJob,
                    rec->GrandCompany, rec->PvpRank, null) != 0) continue;
                var info = items.GetRow(id % Hq);
                var category = info.EquipSlotCategory.Value;
                if (!Fits(slot, category, equipped)) continue;
                plan.Consider(slot, (uint)chest, j, id, info.LevelItem.RowId, info.IsUnique);
            }
        }
        return plan;
    }

    private static bool Fits(int slot, EquipSlotCategory c, uint[] equipped)
    {
        // Do not silently displace another piece to accommodate multi-slot gear.
        if (c.OffHand < 0 && equipped[1] != 0 || c.Head < 0 || c.Body < 0 || c.Gloves < 0 ||
            c.Legs < 0 || c.Feet < 0) return false;
        return slot switch
        {
            0 => c.MainHand > 0, 1 => c.OffHand > 0, 2 => c.Head > 0, 3 => c.Body > 0,
            4 => c.Gloves > 0, 6 => c.Legs > 0, 7 => c.Feet > 0, 8 => c.Ears > 0,
            9 => c.Neck > 0, 10 => c.Wrists > 0, 11 or 12 => c.FingerL > 0 || c.FingerR > 0, _ => false,
        };
    }

    private void Finish(Request r, string message)
    {
        if (Interlocked.CompareExchange(ref pending, null, r) != r) return;
        Status = message;
        log.Information("[自动最强装备] {Result}", message);
    }

    public void Dispose()
    {
        disposed = true;
        armed = false;
        pending = null;
        framework.Update -= Update;
        hook?.Dispose();
    }
}
