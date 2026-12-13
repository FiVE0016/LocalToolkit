using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using AddonText = Lumina.Excel.Sheets.Addon;

namespace LocalToolkit;

internal sealed unsafe class SessionShortcuts : IDisposable
{
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IGameGui gui;
    private readonly IAddonLifecycle lifecycle;
    private readonly IKeyState keys;
    private readonly IPluginLog log;
    private readonly string? exitPrompt;
    private readonly long startupDeadline;
    private bool startupPending;
    private bool sentLogo;
    private long nextTitleCheck;
    private nint confirmingEvent;
    private nint confirmingDialog;
    private int confirmingParam;
    private long exitDeadline;
    private uint exitZone;
    private volatile bool disposed;

    internal SessionShortcuts(ToolboxPreferences preferences, PluginLoadReason reason, IFramework framework,
        IClientState client, ICondition condition, IGameGui gui, IAddonLifecycle lifecycle, IDataManager data,
        IKeyState keys, IPluginLog log)
    {
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.gui = gui;
        this.lifecycle = lifecycle;
        this.keys = keys;
        this.log = log;
        // Addon 115 returns to the title screen. Only 116 requests full game shutdown.
        try { exitPrompt = data.GetExcelSheet<AddonText>().GetRowOrDefault(116)?.Text.ExtractText().Trim(); }
        catch (Exception error) { log.Warning(error, "[启动与退出] 无法读取退出提示，保留游戏退出流程。"); }
        startupPending = reason == PluginLoadReason.Boot && SkipIntro && !client.IsLoggedIn;
        startupDeadline = Environment.TickCount64 + 60_000;
        try
        {
            lifecycle.RegisterListener(AddonEvent.PostSetup, "Logo", OnLogo);
            lifecycle.RegisterListener(AddonEvent.PreReceiveEvent, "SelectYesno", OnConfirmation);
            lifecycle.RegisterListener(AddonEvent.PostReceiveEvent, "SelectYesno", OnConfirmation);
            framework.Update += Update;
            log.Information("[启动与退出] 开屏跳过 {Intro}，本次启动待执行 {Pending}，跳过退出读秒 {Exit}，确认框识别 {Ready}。",
                SkipIntro, startupPending, SkipCountdown, CanRecognizeExit);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal bool SkipIntro => preferences.Current.SkipStartupScreens;
    internal bool SkipCountdown => preferences.Current.SkipExitCountdown;
    private bool CanRecognizeExit => !string.IsNullOrEmpty(exitPrompt) && AgentLobby.MemberFunctionPointers.HandleLogout != null;
    internal string Status => SkipCountdown && !CanRecognizeExit
        ? "未识别当前客户端的退出接口，将沿用游戏流程。"
        : "开屏设置在下次启动时生效。退出时仍由游戏处理断开连接和收尾。";

    internal void SetSkipIntro(bool value)
    {
        preferences.Update(c => c.SkipStartupScreens = value);
        if (!value) startupPending = false;
    }

    internal void SetSkipCountdown(bool value)
    {
        preferences.Update(c => c.SkipExitCountdown = value);
        if (!value) ResetExit();
    }

    private void Update(IFramework _)
    {
        if (disposed || (!startupPending && exitDeadline == 0)) return;
        try
        {
            var now = Environment.TickCount64;
            if (exitDeadline != 0) FinishExit(now);
            if (!startupPending || now < nextTitleCheck) return;
            nextTitleCheck = now + 50;
            if (!CanAdvance(now)) return;

            // The plugin can finish loading after Logo.PostSetup.
            var logo = gui.GetAddonByName("Logo");
            if (logo.IsVisible)
            {
                if (!sentLogo && logo.IsReady) SkipLogo(logo.Address);
                return;
            }
            var menu = gui.GetAddonByName("_TitleMenu");
            if (!menu.IsVisible || !menu.IsReady || gui.GetAddonByName("NowLoading").IsVisible ||
                gui.GetAddonByName("FadeMiddle").IsVisible || gui.GetAddonByName("FadeBack").IsVisible)
                return;
            var title = (AtkUnitBase*)menu.Address;
            if (!title->IsFullyLoaded()) return;
            var panel = title->GetNodeById(3);
            var start = title->GetComponentButtonById(4);
            if (panel == null || panel->Color.A != byte.MaxValue || !panel->IsVisible() ||
                start == null || start->OwnerNode == null || !start->OwnerNode->AtkResNode.IsVisible() || !start->IsEnabled)
                return;
            // Consume before invoking the game. Never retry login or pick a character.
            startupPending = false;
            var value = new AtkValue { Type = AtkValueType.Int, Int = 4 };
            title->FireCallback(1, &value, true);
            log.Information("[启动与退出] 已在标题页选择开始，选角由玩家操作。");
        }
        catch (Exception error) { FailSafe(error); }
    }

    private bool CanAdvance(long now)
    {
        if (!startupPending || disposed) return false;
        if (now >= startupDeadline || !SkipIntro || client.IsLoggedIn || keys[VirtualKey.SHIFT] ||
            gui.GetAddonByName("_CharaSelectListMenu").IsVisible || gui.GetAddonByName("TitleConnect").IsVisible ||
            gui.GetAddonByName("TitleDCWorldMap").IsVisible || gui.GetAddonByName("TitleMovieSelector").IsVisible ||
            gui.GetAddonByName("SelectOk").IsVisible || gui.GetAddonByName("SelectYesno").IsVisible)
        {
            startupPending = false;
            log.Information("[启动与退出] 已停止启动操作，保留当前游戏界面。");
        }
        return startupPending;
    }

    private void OnLogo(AddonEvent _, AddonArgs args)
    {
        if (disposed || sentLogo || !startupPending || args.Addon.IsNull) return;
        try
        {
            if (CanAdvance(Environment.TickCount64)) SkipLogo(args.Addon.Address);
        }
        catch (Exception error) { FailSafe(error); }
    }

    private void SkipLogo(nint address)
    {
        sentLogo = true;
        var logo = (AtkUnitBase*)address;
        var value = new AtkValue { Type = AtkValueType.Int, Int = 0 };
        logo->FireCallback(1, &value, true);
        if (gui.GetAddonByName("Logo").Address == address) logo->Hide(false, false, 1);
        log.Information("[启动与退出] 已请求跳过开屏。");
    }

    private bool CanExit() =>
        SkipCountdown && CanRecognizeExit && client.IsLoggedIn && !client.IsPvP && client.TerritoryType != 0 &&
        !condition[ConditionFlag.InCombat] && !condition[ConditionFlag.BetweenAreas] &&
        !condition[ConditionFlag.BetweenAreas51] && !condition[ConditionFlag.BoundByDuty] &&
        !condition[ConditionFlag.BoundByDuty56] && !condition[ConditionFlag.BoundByDuty95] &&
        !condition[ConditionFlag.InDutyQueue] && !condition[ConditionFlag.WaitingForDutyFinder] &&
        !condition[ConditionFlag.WaitingForDuty] && !condition[ConditionFlag.WatchingCutscene] &&
        !condition[ConditionFlag.WatchingCutscene78] && !condition[ConditionFlag.OccupiedInCutSceneEvent];

    private void OnConfirmation(AddonEvent phase, AddonArgs args)
    {
        if (disposed || !SkipCountdown || args is not AddonReceiveEventArgs input ||
            (AtkEventType)input.AtkEventType != AtkEventType.ButtonClick || input.AtkEvent == 0) return;
        try
        {
            // Only observe the original confirmation. Do not close it or answer it.
            if (phase == AddonEvent.PostReceiveEvent)
            {
                if (input.AtkEvent != confirmingEvent || args.Addon.Address != confirmingDialog ||
                    input.EventParam != confirmingParam)
                {
                    confirmingDialog = confirmingEvent = 0;
                    return;
                }
                confirmingDialog = confirmingEvent = 0;
                if (!args.PreventOriginalRequested)
                    exitDeadline = Environment.TickCount64 + 1_000;
                return;
            }
            ResetExit();
            if (args.PreventOriginalRequested || !args.Addon.IsVisible || !args.Addon.IsReady || !CanExit()) return;
            var dialog = (AddonSelectYesno*)args.Addon.Address;
            var button = dialog->YesButton;
            if (button == null || button->OwnerNode == null || !button->IsEnabled ||
                !button->OwnerNode->AtkResNode.IsVisible() || dialog->PromptText == null) return;
            var ev = (AtkEvent*)input.AtkEvent;
            if (ev->Node != (AtkResNode*)button->OwnerNode && ev->Target != (AtkEventTarget*)button->OwnerNode) return;
            if (!string.Equals(dialog->PromptText->NodeText.ToString().Trim(), exitPrompt, StringComparison.Ordinal)) return;
            var territory = TerritoryInfo.Instance();
            if (territory == null || territory->InSanctuary) return;
            confirmingEvent = input.AtkEvent;
            confirmingDialog = args.Addon.Address;
            confirmingParam = input.EventParam;
            exitZone = client.TerritoryType;
        }
        catch (Exception error) { FailSafe(error); }
    }

    private void FinishExit(long now)
    {
        var valid = now <= exitDeadline && exitZone == client.TerritoryType;
        ResetExit();
        if (!valid || !CanExit()) return;
        var lobby = AgentLobby.Instance();
        if (lobby == null || lobby->FramesUntilLogout != 0 || lobby->LogoutShouldCloseGame) return;
        // Same close-game path and cleanup frames as the client uses when its timer ends.
        log.Information("[启动与退出] 已确认退出游戏，跳过读秒并交给客户端收尾。");
        lobby->HandleLogout(true, 60);
    }

    private void ResetExit()
    {
        confirmingDialog = confirmingEvent = 0;
        exitDeadline = 0;
        exitZone = 0;
    }

    private void FailSafe(Exception error)
    {
        startupPending = false;
        ResetExit();
        log.Warning(error, "[启动与退出] 操作失败，保留游戏原流程。");
    }

    public void Dispose()
    {
        disposed = true;
        startupPending = false;
        ResetExit();
        framework.Update -= Update;
        lifecycle.UnregisterListener(OnLogo);
        lifecycle.UnregisterListener(OnConfirmation);
    }
}
