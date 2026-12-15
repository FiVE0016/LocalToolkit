using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static LocalToolkit.JobGaugeOrder;
using static LocalToolkit.NativeUiLayers;

namespace LocalToolkit;

internal sealed class JobGaugeLayerModule : IDisposable
{
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IGameGui gameGui;
    private readonly IAddonLifecycle lifecycle;
    private readonly IPluginLog log;

    // Moving a second gauge can change the first one's neighbors. Undo in reverse order.
    private readonly List<Move> moved = [];
    private readonly HashSet<Unit> relinquished = [];
    private long nextCheck;
    private bool enabled;
    private bool failed;
    private int disposed;

    internal ToolboxPreferences Preferences { get; }
    internal string Status { get; private set; } = "职业量谱置底未开启。";

    internal JobGaugeLayerModule(ToolboxPreferences preferences, IFramework framework, IClientState client,
        IGameGui gameGui, IAddonLifecycle lifecycle, IPluginLog log)
    {
        Preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.gameGui = gameGui;
        this.lifecycle = lifecycle;
        this.log = log;
        try
        {
            lifecycle.RegisterListener(AddonEvent.PostSetup, Names, OnGaugeEvent);
            lifecycle.RegisterListener(AddonEvent.PostShow, Names, OnGaugeEvent);
            lifecycle.RegisterListener(AddonEvent.PreFinalize, Names, OnGaugeEvent);
            framework.Update += Update;
        }
        catch
        {
            lifecycle.UnregisterListener(OnGaugeEvent);
            throw;
        }
    }

    private void OnGaugeEvent(AddonEvent evt, AddonArgs args)
    {
        // Never modify a depth list while the client is setting up or drawing an addon.
        if (evt == AddonEvent.PreFinalize)
        {
            var address = args.Addon.Address;
            moved.RemoveAll(item => item.Target.Address == address);
            relinquished.RemoveWhere(item => item.Address == address);
        }
        nextCheck = 0;
    }

    private unsafe void Update(IFramework _)
    {
        if (Volatile.Read(ref disposed) != 0 || framework.IsFrameworkUnloading) return;
        var requested = Preferences.Current.JobGaugesBehindUi;
        if (enabled != requested)
        {
            enabled = requested;
            nextCheck = 0;
            failed = false;
            relinquished.Clear();
            if (!enabled) Restore();
        }
        if (!enabled || failed || Environment.TickCount64 < nextCheck) return;
        nextCheck = Environment.TickCount64 + 1000;
        if (!client.IsLoggedIn)
        {
            moved.Clear();
            relinquished.Clear();
            Status = "等待进入游戏。";
            return;
        }

        try
        {
            var ui = RaptureAtkModule.Instance();
            if (ui == null || !ui->IsHudInitialized)
            {
                Status = "等待游戏界面初始化。";
                return;
            }

            var manager = &ui->RaptureAtkUnitManager;
            var count = 0;
            var behind = 0;
            foreach (var name in Names)
            {
                var addon = gameGui.GetAddonByName(name);
                if (addon.IsNull || !addon.IsReady || !addon.IsVisible || addon.Id == 0 || addon.Name != name) continue;
                var gauge = new Unit(addon.Address, addon.Id);
                count++;
                if (!relinquished.Contains(gauge) && PlaceGauge(manager, name, gauge))
                    behind++;
            }

            Status = count switch
            {
                0 => "等待职业量谱显示。",
                _ when behind == count => $"已置底 {behind} 个原生职业量谱。",
                _ => $"已置底 {behind} / {count} 个量谱。其余量谱的层级未确认或由其他界面管理。",
            };
        }
        catch (Exception error)
        {
            failed = true;
            log.Warning(error, "职业量谱层级接口不可用，暂停置底。");
            Restore();
            Status = "无法调整职业量谱层级，已暂停。";
        }
    }

    private unsafe bool PlaceGauge(RaptureAtkUnitManager* manager, string name, Unit gauge)
    {
        var addon = (AtkUnitBase*)gauge.Address;
        var depth = addon->DepthLayer;
        var layers = manager->DepthLayers;
        Span<Unit> buffer = stackalloc Unit[256];
        if (!FindLayer(layers, depth, gauge, buffer, out var layerIndex, out var index) ||
            !TryBackLayer(layerIndex, depth, out var back)) return false;

        var original = Original(depth, buffer[..layers[layerIndex].Count], index);
        if (!ReadLayer(ref layers[0], back, buffer, out var leadingGauges)) return false;
        var prior = moved.FindIndex(item => item.Target == gauge);
        switch (Decide(layerIndex, index, leadingGauges, prior >= 0))
        {
            case Decision.AlreadyBehind:
                return true;
            case Decision.LeaveAlone:
                moved.RemoveAt(prior);
                relinquished.Add(gauge);
                return false;
        }

        if (layerIndex != 0 && layers[0].Count == buffer.Length) return false;
        var destination = BehindUi(back, buffer[..layers[0].Count], leadingGauges);
        var move = prior >= 0 ? moved[prior] : new Move(name, gauge, original, layerIndex, back);
        if (!manager->SetAddonDepthLayerAndOrder(addon, back, destination.Before.Id, destination.After.Id))
        {
            relinquished.Add(gauge);
            return false;
        }
        if (prior < 0) moved.Add(move);
        // A changed depth alone doesn't prove the gauge is behind siblings on the back layer.
        if (ReadLayer(ref layers[0], back, buffer, out leadingGauges) &&
            buffer[..leadingGauges].Contains(gauge)) return true;
        if (RestoreOne(gameGui, manager, move)) moved.Remove(move);
        relinquished.Add(gauge);
        return false;
    }

    private unsafe void Restore()
    {
        Status = "职业量谱置底未开启。";
        if (moved.Count == 0) return;
        try
        {
            var manager = RaptureAtkUnitManager.Instance();
            if (manager == null || !client.IsLoggedIn) return;
            for (var i = moved.Count - 1; i >= 0; i--)
                if (!RestoreOne(gameGui, manager, moved[i]))
                    Status = "已关闭。部分量谱的原始顺序未能恢复。";
        }
        catch (Exception error)
        {
            Status = "已关闭，量谱顺序恢复失败。";
            log.Warning(error, "恢复职业量谱顺序失败。");
        }
        finally { moved.Clear(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        framework.Update -= Update;
        try { lifecycle.UnregisterListener(OnGaugeEvent); }
        finally
        {
            if (framework.IsInFrameworkUpdateThread) Restore();
            else if (!framework.IsFrameworkUnloading) _ = framework.RunOnFrameworkThread(Restore);
        }
    }
}
