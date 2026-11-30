using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.NativeWrapper;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace LocalToolkit;

internal sealed class OrderHotbar(
    IAddonLifecycle lifecycle,
    IGameGui gameGui,
    IFramework framework,
    IPluginLog log,
    bool autoHide) : IDisposable
{
    // CN ui/uld/gcarmyorder.uld references Addon[10697] (号令) and contains three order slots.
    public const string AddonName = "GcArmyOrder";

    private static readonly AddonEvent[] ObservedEvents =
    [
        AddonEvent.PostSetup,
        AddonEvent.PostOpen,
        AddonEvent.PostClose,
        AddonEvent.PostShow,
        AddonEvent.PostHide,
        AddonEvent.PreFinalize,
        AddonEvent.PreDraw,
    ];

    private volatile DetectionState state = DetectionState.Checking;
    private volatile bool enabled = autoHide;
    private HiddenAddon? hiddenByPlugin;
    private nint failedHideAddress;
    private bool applyingVisibility;
    private int refreshQueued;
    private int disposed;

    private readonly record struct HiddenAddon(nint Address, ushort Id, byte ShowHideFlags)
    {
        public bool Matches(AtkUnitBasePtr addon) => addon.Address == Address && addon.Id == Id;
    }

    private enum DetectionState
    {
        Checking,
        Missing,
        Initializing,
        GameHidden,
        GameVisible,
        PluginHidden,
        HideFailed,
    }

    public bool Enabled
    {
        get => this.enabled;
        set => this.enabled = value;
    }

    public string StatusText => this.state switch
    {
        DetectionState.Checking => "正在检测",
        DetectionState.Missing => "未检测到",
        DetectionState.Initializing => "已检测到，等待初始化",
        DetectionState.GameHidden => "已检测到，游戏未显示",
        DetectionState.GameVisible when this.enabled => "已检测到，等待隐藏",
        DetectionState.GameVisible => "已检测到，由游戏显示",
        DetectionState.PluginHidden => "已检测到，已隐藏",
        DetectionState.HideFailed => "已检测到，隐藏失败，游戏仍显示号令栏",
        _ => "状态未知",
    };

    public void Start()
    {
        foreach (var eventType in ObservedEvents)
            lifecycle.RegisterListener(eventType, AddonName, this.OnAddonEvent);
    }

    public void Refresh()
    {
        if (framework.IsInFrameworkUpdateThread && !framework.IsFrameworkUnloading && Volatile.Read(ref this.disposed) == 0)
            this.Reconcile(gameGui.GetAddonByName(AddonName));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
            return;

        try
        {
            lifecycle.UnregisterListener(this.OnAddonEvent);
        }
        finally
        {
            if (framework.IsInFrameworkUpdateThread)
                this.RestoreOnDispose();
            else if (!framework.IsFrameworkUnloading)
                _ = framework.RunOnFrameworkThread(this.RestoreOnDispose);
        }
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (Volatile.Read(ref this.disposed) != 0)
            return;

        var addon = args.Addon;
        if (eventType == AddonEvent.PreFinalize)
        {
            this.ForgetAddon(addon.Address);
            this.SetState(DetectionState.Missing, default, nameof(AddonEvent.PreFinalize));
            return;
        }

        if (this.applyingVisibility || addon.IsNull)
            return;

        if (eventType == AddonEvent.PreDraw)
        {
            // Drawing can resume without a Show callback. Change native visibility outside this callback.
            if (this.enabled && addon.IsReady && addon.IsVisible && addon.Address != this.failedHideAddress)
                this.QueueRefresh();
            return;
        }

        if ((eventType is AddonEvent.PostHide or AddonEvent.PostClose) && !args.PreventOriginalRequested && !addon.IsVisible)
        {
            // The game has now hidden this addon on its own. The plugin no longer owns a restore.
            this.ForgetAddon(addon.Address);
            this.SetState(DetectionState.GameHidden, addon, eventType.ToString());
            return;
        }

        if (eventType is AddonEvent.PostSetup or AddonEvent.PostOpen or AddonEvent.PostShow)
        {
            this.failedHideAddress = 0;
            this.QueueRefresh();
        }
    }

    private void QueueRefresh()
    {
        if (framework.IsFrameworkUnloading || Interlocked.Exchange(ref this.refreshQueued, 1) != 0)
            return;

        _ = framework.RunOnTick(() =>
        {
            Interlocked.Exchange(ref this.refreshQueued, 0);
            try
            {
                this.Refresh();
            }
            catch (Exception error)
            {
                log.Error(error, "处理分队号令栏显示状态失败。");
            }
        }, delayTicks: 1);
    }

    private unsafe void Reconcile(AtkUnitBasePtr addon)
    {
        if (this.hiddenByPlugin is { } tracked && !tracked.Matches(addon))
            this.hiddenByPlugin = null;

        if (!this.enabled && this.hiddenByPlugin.HasValue)
        {
            this.RestoreVisibility(addon);
            addon = gameGui.GetAddonByName(AddonName);
        }

        if (addon.IsNull || !addon.IsReady)
        {
            this.SetState(addon.IsNull ? DetectionState.Missing : DetectionState.Initializing, addon, "检测");
            return;
        }

        if (!addon.IsVisible)
        {
            this.SetState(this.hiddenByPlugin.HasValue ? DetectionState.PluginHidden : DetectionState.GameHidden, addon, "检测");
            return;
        }

        if (!this.enabled)
        {
            this.SetState(DetectionState.GameVisible, addon, "检测");
            return;
        }

        var address = addon.Address;
        var id = addon.Id;
        this.hiddenByPlugin = null;
        this.failedHideAddress = address;
        this.applyingVisibility = true;
        try
        {
            // Do not set any native hide flags or run the addon's close callback.
            ((AtkUnitBase*)address)->Hide(true, false, 0);
        }
        finally
        {
            this.applyingVisibility = false;
        }

        addon = gameGui.GetAddonByName(AddonName);
        if (addon.Address != address || addon.IsNull || addon.Id != id || !addon.IsReady)
            return;

        if (addon.IsVisible)
        {
            this.SetState(DetectionState.HideFailed, addon, "原生隐藏");
            return;
        }

        this.hiddenByPlugin = new HiddenAddon(address, id, ((AtkUnitBase*)address)->ShowHideFlags);
        this.failedHideAddress = 0;
        this.SetState(DetectionState.PluginHidden, addon, "原生隐藏");

        var stage = AtkStage.Instance();
        if (stage != null)
            stage->TooltipManager.HideTooltip(id);
    }

    private unsafe void RestoreVisibility(AtkUnitBasePtr addon)
    {
        var tracked = this.hiddenByPlugin;
        this.hiddenByPlugin = null;
        if (tracked is not { } hidden || !hidden.Matches(addon) || !addon.IsReady || addon.IsVisible)
            return;

        var unit = (AtkUnitBase*)addon.Address;
        if (unit->ShowHideFlags != hidden.ShowHideFlags)
            return;

        this.applyingVisibility = true;
        try
        {
            unit->Show(true, 0);
        }
        finally
        {
            this.applyingVisibility = false;
        }
    }

    private void RestoreOnDispose()
    {
        if (!framework.IsInFrameworkUpdateThread || framework.IsFrameworkUnloading)
            return;

        try
        {
            this.RestoreVisibility(gameGui.GetAddonByName(AddonName));
        }
        catch (Exception error)
        {
            log.Error(error, "卸载时恢复分队号令栏失败。");
        }
    }

    private void ForgetAddon(nint address)
    {
        if (this.hiddenByPlugin?.Address == address)
            this.hiddenByPlugin = null;
        if (this.failedHideAddress == address)
            this.failedHideAddress = 0;
    }

    private void SetState(DetectionState next, AtkUnitBasePtr addon, string source)
    {
        var previous = this.state;
        if (previous == next)
            return;

        this.state = next;
        if ((previous is DetectionState.Checking or DetectionState.Missing) && !addon.IsNull)
            log.Information("Detected {AddonName} (ID {AddonId}) via {Source}.", AddonName, addon.Id, source);

        log.Debug("{AddonName}: {Previous} -> {Next} via {Source}.", AddonName, previous, next, source);
    }
}
