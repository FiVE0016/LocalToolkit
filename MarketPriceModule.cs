using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Item = Lumina.Excel.Sheets.Item;

namespace LocalToolkit;

internal sealed class MarketPriceModule : IDisposable
{
    private readonly ToolboxPreferences preferences;
    private readonly IDalamudPluginInterface pi;
    private readonly IGameGui gui;
    private readonly IDataManager data;
    private readonly IClientState client;
    private readonly IPluginLog log;
    private readonly HttpClient http;
    private readonly MarketLookup lookup;
    private ulong lastRaw;
    private uint item;
    private bool hasHq, active, disposed, observedSplit, observedSingle;
    private long resumeAt;

    internal MarketPriceModule(ToolboxPreferences preferences, IDalamudPluginInterface pi, IGameGui gui,
        IDataManager data, IClientState client, IPluginLog log)
    {
        this.preferences = preferences;
        this.pi = pi;
        this.gui = gui;
        this.data = data;
        this.client = client;
        this.log = log;
        http = MarketPrices.CreateClient();
        lookup = new((id, hq, token) => Task.Run(() => MarketPrices.FetchAsync(http, id, hq, token), token));
        pi.UiBuilder.Draw += Draw;
        log.Information("[国服比价] 物品悬停 {Enabled}，普通和优质分开显示 {Split}。",
            preferences.Current.MarketHover, preferences.Current.MarketSplitQuality);
    }

    private void Identify(ulong raw)
    {
        item = 0;
        hasHq = false;
        lastRaw = raw;
        if (raw is 0 or >= 2000000) return;
        var (id, kind) = ItemUtil.GetBaseId((uint)raw);
        if (id is 0 or >= 500000 || kind is not (ItemKind.Normal or ItemKind.Hq) ||
            data.GetExcelSheet<Item>().GetRowOrDefault(id) is not
                { IsUntradable: false, ItemSearchCategory.RowId: > 0, AlwaysCollectable: false } row ||
            kind == ItemKind.Hq && !row.CanBeHq) return;
        item = id;
        hasHq = row.CanBeHq;
    }

    private void Draw()
    {
        if (disposed) return;
        var now = Environment.TickCount64;
        if (now < resumeAt) return;
        try
        {
            var cfg = preferences.Current;
            if (!cfg.MarketHover || !client.IsLoggedIn)
            {
                if (active)
                {
                    lookup.Reset();
                    active = false;
                    lastRaw = 0;
                }
                return;
            }

            active = true;
            var raw = gui.GameUiHidden ? 0UL : gui.HoveredItem;
            if (raw == 0)
            {
                lastRaw = item = 0;
                lookup.Poll(0, false, now);
                return;
            }
            if (raw != lastRaw) Identify(raw);
            if (item == 0) { lookup.Poll(0, false, now); return; }

            var tip = gui.GetAddonByName("ItemDetail");
            if (!tip.IsReady || !tip.IsVisible) { lookup.Poll(0, false, now); return; }
            if (lookup.Poll(item, hasHq && cfg.MarketSplitQuality, now) is not { } view) return;
            if (view.HighQuality is { } high && !observedSplit && view.First.Listings.Length > 0 && high.Listings.Length > 0)
            {
                observedSplit = true;
                log.Information("[国服比价] 首次取得分组在售报价，普通 {Normal} 条，优质 {High} 条。",
                    view.First.Listings.Length, high.Listings.Length);
            }
            else if (view.HighQuality == null && !observedSingle && view.First.Listings.Length > 0)
            {
                observedSingle = true;
                log.Information("[国服比价] 首次取得单组在售报价 {Count} 条。", view.First.Listings.Length);
            }
            MarketPricePopup.Draw(ImGui.GetMainViewport().Pos + tip.Position, tip.ScaledSize,
                view.First, view.HighQuality);
        }
        catch (Exception ex)
        {
            resumeAt = now + 15000;
            lastRaw = 0;
            lookup.Reset();
            log.Warning("[国服比价] 物品提示稍后重试。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pi.UiBuilder.Draw -= Draw;
        lookup.Dispose();
        http.Dispose();
    }
}
