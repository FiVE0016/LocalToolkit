using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static LocalToolkit.JobGaugeOrder;
using static LocalToolkit.NativeUiLayers;
using Panel = LocalToolkit.QuickPanelOrder;

namespace LocalToolkit;

internal sealed class QuickPanelLayerModule : IDisposable
{
    private const string Off = "快捷面板置顶未开启。";
    private const string Waiting = "等待快捷面板和消息窗口稳定显示。";
    private const string Unconfirmed = "未确认快捷面板位于消息窗口上方，已停止调整。";
    private static readonly string[] ChatNames =
        ["ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3"];
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IGameGui gameGui;
    private readonly IAddonLifecycle lifecycle;
    private readonly IPluginLog log;
    private Unit? observed, owned;
    private long nextCheck, stableSince;
    private bool enabled, attempted, paused, reported;
    private int disposed;

    internal ToolboxPreferences Preferences { get; }
    internal string Status { get; private set; } = Off;

    internal QuickPanelLayerModule(ToolboxPreferences preferences, IFramework framework, IClientState client,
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
            lifecycle.RegisterListener(AddonEvent.PreFinalize, Panel.AddonName, OnFinalize);
            framework.Update += Update;
        }
        catch
        {
            lifecycle.UnregisterListener(OnFinalize);
            throw;
        }
    }

    private void OnFinalize(AddonEvent evt, AddonArgs args)
    {
        if (observed?.Address == args.Addon.Address) Forget();
    }

    private void Forget()
    {
        observed = owned = null;
        stableSince = 0;
        attempted = reported = false;
    }

    private unsafe void Update(IFramework sender)
    {
        if (Volatile.Read(ref disposed) != 0 || framework.IsFrameworkUnloading) return;
        var requested = Preferences.Current.QuickPanelOnTop;
        if (enabled != requested)
        {
            enabled = requested;
            if (!enabled) Restore();
            paused = false;
            nextCheck = 0;
        }
        if (!enabled || paused) return;
        var now = Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 350;
        Status = attempted ? Unconfirmed : Waiting;
        try
        {
            if (!client.IsLoggedIn)
            {
                Forget();
                return;
            }
            var ui = RaptureAtkModule.Instance();
            if (ui == null || !ui->IsHudInitialized)
            {
                stableSince = 0;
                return;
            }
            Refresh(&ui->RaptureAtkUnitManager, now);
        }
        catch (Exception error)
        {
            paused = true;
            owned = null;
            Status = Unconfirmed;
            log.Warning("快捷面板层级检查异常，已停止调整。{Error}", DiagnosticPrivacy.Error(error));
        }
    }

    private unsafe void Refresh(RaptureAtkUnitManager* manager, long now)
    {
        var addon = gameGui.GetAddonByName(Panel.AddonName);
        if (addon.IsNull || !addon.IsReady || !addon.IsVisible || addon.Id == 0 ||
            !Panel.MatchesName(((AtkUnitBase*)addon.Address)->Name))
        {
            stableSince = 0;
            Status = "等待快捷面板显示。";
            return;
        }

        var panel = new Unit(addon.Address, addon.Id);
        if (observed != panel)
        {
            Forget();
            observed = panel;
        }

        var unit = (AtkUnitBase*)addon.Address;
        var depth = unit->DepthLayer;
        var draw = unit->DrawOrderIndex;
        var root = unit->ParentId == 0 && unit->HostId == 0;
        var chat = ChatOrder();
        if (chat == null || draw is 0 or ushort.MaxValue)
        {
            stableSince = 0;
            return;
        }
        var (chatDepth, chatDraw) = chat.Value;
        if (Panel.Above(depth, draw, chatDepth, chatDraw))
        {
            Status = "已核对快捷面板的层级和绘制顺序，均高于消息窗口。";
            if (!reported)
                log.Information("快捷面板绘序复核通过，面板 {Depth}/{Draw}，消息窗口 {ChatDepth}/{ChatDraw}。",
                    depth, draw, chatDepth, chatDraw);
            reported = true;
            stableSince = 0;
            return;
        }

        // Never retry on a negative result, a redraw, loss of focus or a change by another plugin.
        if (attempted) return;
        if (depth != Panel.Normal || chatDepth != Panel.Normal || !root)
        {
            stableSince = 0;
            Status = "当前层级或窗口归属不符合调整条件，保留原状。";
            return;
        }
        if (stableSince == 0) stableSince = now;
        if (!Panel.CanRaise(depth, chatDepth, root, attempted, now - stableSince >= 300,
            CanChangeLayer(manager->DepthLayers, panel, depth, Panel.Raised)) ||
            AtkUnitManager.MemberFunctionPointers.SetAddonDepthLayer == null) return;

        // Use one depth change by ID. Do not modify any list, insert after another
        // window, change focus, or use a high system layer. All later checks are read-only.
        attempted = true;
        reported = false;
        var accepted = manager->SetAddonDepthLayer(panel.Id, Panel.Raised);
        if (accepted && observed == panel) owned = panel;
        Status = accepted ? "等待复核消息窗口的绘制顺序。" : Unconfirmed;
        log.Information("快捷面板单次升层请求，返回 {Accepted}。面板 {Depth}/{Draw}，消息窗口 {ChatDepth}/{ChatDraw}。",
            accepted, depth, draw, chatDepth, chatDraw);
    }

    private unsafe (uint Depth, ushort Draw)? ChatOrder()
    {
        uint depth = 0;
        ushort draw = 0;
        foreach (var name in ChatNames)
        {
            var chat = gameGui.GetAddonByName(name);
            if (chat.IsNull || !chat.IsReady || !chat.IsVisible || chat.Name != name) continue;
            var unit = (AtkUnitBase*)chat.Address;
            if (unit->DrawOrderIndex is 0 or ushort.MaxValue || unit->DepthLayer == 0) return null;
            depth = Math.Max(depth, unit->DepthLayer);
            draw = Math.Max(draw, unit->DrawOrderIndex);
        }
        return draw == 0 ? null : (depth, draw);
    }

    private unsafe void Restore()
    {
        Status = Off;
        var target = owned;
        Forget();
        if (target == null || framework.IsFrameworkUnloading || !client.IsLoggedIn) return;
        try
        {
            var ui = RaptureAtkModule.Instance();
            if (ui == null || !ui->IsHudInitialized) return;
            var addon = gameGui.GetAddonByName(Panel.AddonName);
            if (addon.IsNull || !addon.IsReady || addon.Name != Panel.AddonName) return;
            var panel = new Unit(addon.Address, addon.Id);
            if (panel != target) return;
            var unit = (AtkUnitBase*)addon.Address;
            var manager = &ui->RaptureAtkUnitManager;
            var depth = unit->DepthLayer;
            if (!Panel.CanRestore(panel, target, depth, unit->ParentId == 0 && unit->HostId == 0,
                CanChangeLayer(manager->DepthLayers, panel, depth, Panel.Normal))) return;
            if (AtkUnitManager.MemberFunctionPointers.SetAddonDepthLayer == null ||
                !manager->SetAddonDepthLayer(panel.Id, Panel.Normal))
                Status = "已关闭，未能恢复快捷面板原来的层级。";
        }
        catch (Exception error)
        {
            Status = "已关闭，未能恢复快捷面板原来的层级。";
            log.Warning("快捷面板恢复失败。{Error}", DiagnosticPrivacy.Error(error));
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        framework.Update -= Update;
        try { lifecycle.UnregisterListener(OnFinalize); }
        finally
        {
            if (framework.IsInFrameworkUpdateThread) Restore();
            else if (!framework.IsFrameworkUnloading) _ = framework.RunOnFrameworkThread(Restore);
        }
    }
}
