using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace LocalToolkit;

internal sealed unsafe class AutoPotionModule : IDisposable
{
    private const uint RestoreHpItemAction = 847;
    private const uint HighQualityOffset = 1_000_000;
    private const ulong NoTarget = 0xE0000000;
    private const uint AnyBagSlot = 0xFFFF;
    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Dictionary<uint, HealingPotion?> classifiedItems = [];
    private readonly HashSet<uint> seenItems = [];
    private readonly List<HealingPotion> carried = [];
    private readonly List<HealingPotion> ready = [];
    private ExcelSheet<Item>? itemSheet;
    private long nextPoll;
    private volatile bool failed;
    private volatile bool disposed;

    internal AutoPotionModule(ToolboxPreferences preferences, IFramework framework, IClientState client,
        ICondition condition, IObjectTable objects, IDataManager data, IPluginLog log)
    {
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.data = data;
        this.log = log;
        log.Information("[自动喝药] 模块已就绪，开关{State}，仅限副本 {DutyOnly}，仅限战斗 {CombatOnly}。",
            Enabled ? "已启用" : "已关闭", DutyOnly, CombatOnly);
        framework.Update += Update;
    }

    internal bool Enabled => preferences.Current.AutoUseHealingPotions;
    internal bool DutyOnly => preferences.Current.AutoUseHealingPotionsInDutyOnly;
    internal bool CombatOnly => preferences.Current.AutoUseHealingPotionsInCombatOnly;
    internal bool Available => !failed && ActionManager.MemberFunctionPointers.GetActionStatus != null &&
        ActionManager.MemberFunctionPointers.UseAction != null &&
        InventoryManager.MemberFunctionPointers.GetInventoryContainer != null;

    internal void SetEnabled(bool enabled) =>
        preferences.Update(configuration => configuration.AutoUseHealingPotions = enabled);

    internal void SetDutyOnly(bool enabled) =>
        preferences.Update(configuration => configuration.AutoUseHealingPotionsInDutyOnly = enabled);

    internal void SetCombatOnly(bool enabled) =>
        preferences.Update(configuration => configuration.AutoUseHealingPotionsInCombatOnly = enabled);

    private static bool AllowsUse(Configuration settings, ICondition flags) =>
        settings.AutoUseHealingPotions &&
        (!settings.AutoUseHealingPotionsInCombatOnly || flags[ConditionFlag.InCombat]) &&
        (!settings.AutoUseHealingPotionsInDutyOnly || flags[ConditionFlag.BoundByDuty] ||
            flags[ConditionFlag.BoundByDuty56] || flags[ConditionFlag.BoundByDuty95]);

    private void Update(IFramework _)
    {
        if (disposed || !Enabled)
            return;
        var now = Environment.TickCount64;
        if (now < nextPoll)
            return;
        nextPoll = now + 200;
        if (!Available || !client.IsLoggedIn || client.IsPvP ||
            !AllowsUse(preferences.Current, condition) ||
            condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
            condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] ||
            condition[ConditionFlag.WatchingCutscene78] || condition[ConditionFlag.Casting])
            return;
        try
        {
            var player = objects.LocalPlayer;
            if (player == null || player.IsDead || player.CurrentHp == 0 || player.CurrentHp >= player.MaxHp)
                return;
            var manager = ActionManager.Instance();
            var inventory = InventoryManager.Instance();
            if (manager == null || inventory == null || manager->AnimationLock > 0 || manager->ActionQueued)
                return;

            itemSheet ??= data.GetExcelSheet<Item>();
            if (!ReadCarriedPotions(inventory, itemSheet))
                return;
            var currentHp = player.CurrentHp;
            var maxHp = player.MaxHp;
            if (AutoPotionPlanner.Select(currentHp, maxHp, carried) is not { } preferred)
                return;

            var potion = ChooseReadyPotion(manager, currentHp, maxHp, preferred);
            if (potion is not { } selected || disposed || !AllowsUse(preferences.Current, condition))
                return;

            nextPoll = now + 1_200;
            if (!manager->UseAction(ActionType.Item, ActionId(selected), NoTarget, AnyBagSlot))
                return;

            var name = itemSheet.GetRow(selected.ItemId).Name.ToString();
            log.Information("[自动喝药] 已请求使用「{Item}」{Quality}。HP {Current}/{Max}，预计回复 {Heal}。",
                name, selected.HighQuality ? "（优质）" : string.Empty,
                currentHp, maxHp, AutoPotionPlanner.EffectiveHeal(maxHp, selected));
        }
        catch (Exception error)
        {
            failed = true;
            log.Warning(error, "[自动喝药] 读取药品或使用物品失败，已暂停至下次加载。");
        }
    }

    private bool ReadCarriedPotions(InventoryManager* inventory, ExcelSheet<Item> items)
    {
        carried.Clear();
        seenItems.Clear();
        foreach (var kind in Bags)
        {
            var bag = inventory->GetInventoryContainer(kind);
            if (bag == null || !bag->IsLoaded || bag->Size is <= 0 or > ushort.MaxValue ||
                bag->VirtualTable == null || bag->VirtualTable->GetInventorySlot == null)
                return false;
            for (var slot = 0; slot < bag->Size; ++slot)
            {
                var item = bag->GetInventorySlot(slot);
                if (item == null || item->IsSymbolic || item->ItemId is 0 or >= HighQualityOffset ||
                    item->Quantity <= 0 || (item->Flags & InventoryItem.ItemFlags.Collectable) != 0)
                    continue;
                var highQuality = (item->Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                var id = item->ItemId + (highQuality ? HighQualityOffset : 0);
                if (!seenItems.Add(id))
                    continue;
                if (!classifiedItems.TryGetValue(id, out var classified))
                {
                    classified = items.TryGetRow(item->ItemId, out var row) && TryReadPotion(row, highQuality, out var potion)
                        ? potion
                        : null;
                    classifiedItems[id] = classified;
                }
                if (classified is { } available)
                    carried.Add(available);
            }
        }
        return true;
    }

    internal static bool TryReadPotion(Item item, bool highQuality, out HealingPotion potion)
    {
        potion = default;
        if ((highQuality && !item.CanBeHq) || item.ItemAction.ValueNullable is not { } action ||
            action.Action.RowId != RestoreHpItemAction)
            return false;
        var values = highQuality ? action.DataHQ : action.Data;
        if (values[0] is 0 or > 100 || values[1] == 0)
            return false;
        potion = new(item.RowId, highQuality, values[0], values[1]);
        return true;
    }

    private HealingPotion? ChooseReadyPotion(ActionManager* manager, uint currentHp, uint maxHp, HealingPotion preferred)
    {
        if (IsReady(manager, preferred))
            return preferred;
        ready.Clear();
        foreach (var potion in carried)
            if (potion != preferred && IsReady(manager, potion))
                ready.Add(potion);
        return AutoPotionPlanner.Select(currentHp, maxHp, ready);
    }

    private static uint ActionId(HealingPotion potion) =>
        potion.ItemId + (potion.HighQuality ? HighQualityOffset : 0);

    private static bool IsReady(ActionManager* manager, HealingPotion potion) =>
        manager->GetActionStatus(ActionType.Item, ActionId(potion), NoTarget) == 0;

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
    }
}
