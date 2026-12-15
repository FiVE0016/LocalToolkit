using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace LocalToolkit;

internal sealed unsafe class SheathedAutomationModule : IDisposable
{
    private enum State { Disabled, WaitingForPlayer, WaitingForAutoDuty, AutoDuty, DutyNavigation, Quest, Navigation, Drawn, ManualTarget, Paused }

    private readonly DailyStartup daily;
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly Func<bool>? hasManualAttackTarget;
    private readonly SheathedAutomationAdapters adapters;
    private readonly ICallGateProvider<bool> pause;
    private readonly ICallGateSubscriber<bool> questRunning;
    private readonly ICallGateSubscriber<bool> lifestreamBusy;
    private readonly ICallGateSubscriber<bool> bossAi;
    private readonly ICallGateSubscriber<bool> pathfinding;
    private readonly ICallGateSubscriber<bool> navPathfinding;
    private readonly ICallGateSubscriber<bool> followingPath;
    private volatile bool disposed;
    private volatile string status = "正在检查收刀状态。";
    private State? previous;
    private long nextWarning;

    internal SheathedAutomationModule(DailyStartup daily, IDalamudPluginInterface pi, ToolboxPreferences preferences, IFramework framework,
        IClientState client, ICondition condition, IObjectTable objects, IPluginLog log, Func<bool>? hasManualAttackTarget = null)
    {
        this.daily = daily;
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.log = log;
        this.hasManualAttackTarget = hasManualAttackTarget;
        adapters = new(pi, log, IsPaused) { DutyFramework = framework };
        questRunning = pi.GetIpcSubscriber<bool>("Questionable.IsRunning");
        lifestreamBusy = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy");
        bossAi = pi.GetIpcSubscriber<bool>("BossMod.AI.IsEnabled");
        pathfinding = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
        navPathfinding = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.PathfindInProgress");
        followingPath = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        pause = pi.GetIpcProvider<bool>("LocalToolkit.SheathedAutomation.IsPaused");
        pause.RegisterFunc(IsPaused);
        framework.Update += Update;
    }

    internal bool Enabled => preferences.Current.PauseAutomationWhenSheathed;
    internal string Status => status;

    internal void SetEnabled(bool value) => _ = framework.RunOnFrameworkThread(() =>
    {
        if (disposed || value == Enabled) return;
        try { preferences.Update(config => config.PauseAutomationWhenSheathed = value); }
        catch (Exception error) { Warn(error); }
    });

    internal bool IsPaused()
    {
        if (!framework.IsInFrameworkUpdateThread) return false;
        try { return ReadState() == State.Paused; }
        catch (Exception error) { Warn(error); return false; }
    }

    internal bool CanPosition(bool allowDuty, out bool duty)
    {
        duty = false;
        if (disposed || !framework.IsInFrameworkUpdateThread ||
            !adapters.TryReadDutyActivity(out duty, out var navigating) || navigating || (duty && !allowDuty) ||
            Running(questRunning) || Running(lifestreamBusy) || Running(pathfinding) ||
            Running(navPathfinding) || Running(followingPath)) return false;
        return !Enabled || duty || objects.LocalPlayer is { Address: not 0 } player &&
            (((Character*)player.Address)->IsWeaponDrawn || hasManualAttackTarget?.Invoke() == true);
    }

    internal bool CanApproachCombat()
    {
        if (disposed || !framework.IsInFrameworkUpdateThread)
            return false;
        try
        {
            return adapters.TryReadDutyActivity(out var duty, out var dutyNavigation) && !duty && !dutyNavigation &&
                   !Running(questRunning) && !Running(lifestreamBusy) && !Running(bossAi) &&
                   (!Enabled || objects.LocalPlayer is { Address: not 0 } player &&
                       (((Character*)player.Address)->IsWeaponDrawn || hasManualAttackTarget?.Invoke() == true));
        }
        catch (Exception error) { Warn(error); return false; }
    }

    private State ReadState()
    {
        if (disposed || !Enabled) return State.Disabled;
        if (!client.IsLoggedIn || client.IsPvP || condition[ConditionFlag.BetweenAreas] ||
            condition[ConditionFlag.BetweenAreas51] || objects.LocalPlayer is not { IsDead: false } player || player.Address == 0)
            return State.WaitingForPlayer;
        if (!adapters.TryReadDutyActivity(out var dutyRunning, out var dutyNavigation)) return State.WaitingForAutoDuty;
        if (dutyRunning) return State.AutoDuty;
        if (dutyNavigation) return State.DutyNavigation;
        if (Running(questRunning)) return State.Quest;
        if (Running(pathfinding) || Running(navPathfinding) || Running(followingPath)) return State.Navigation;
        if (((Character*)player.Address)->IsWeaponDrawn) return State.Drawn;
        return hasManualAttackTarget?.Invoke() == true ? State.ManualTarget : State.Paused;
    }

    private static bool Running(ICallGateSubscriber<bool> channel) => channel.HasFunction && channel.InvokeFunc();

    private static bool ShouldLog(State? state) =>
        state is State.WaitingForAutoDuty or State.Paused or State.AutoDuty or State.DutyNavigation or State.Quest or
            State.Navigation or State.ManualTarget;

    private void Update(IFramework _)
    {
        if (disposed || !daily.Ready) return;
        try
        {
            var problem = Enabled || preferences.Current.ApproachBlockedTarget || preferences.Current.MeleePositionals
                ? adapters.Refresh() : null;
            var state = ReadState();
            var text = state switch
            {
                State.Disabled => "收刀暂停已关闭。",
                State.WaitingForPlayer => "等待进入可操作的 PvE 场景。",
                State.WaitingForAutoDuty => "正在确认 AutoDuty 的运行状态。",
                State.AutoDuty => "AutoDuty 正在运行，收刀暂停已跳过。",
                State.DutyNavigation => "AutoDuty 正在移动或寻路，收刀暂停已跳过。",
                State.Quest => "QST 正在执行任务，收刀暂停已跳过。",
                State.Navigation => "自动寻路正在算路或移动，收刀暂停已跳过。",
                State.Drawn => "已拔刀，自动操作可以继续。",
                State.ManualTarget => "已手动锁定敌人，收刀时允许自动循环。",
                _ => "已收刀，已暂停支持的自动操作。",
            };
            status = problem == null ? text : text + " " + problem;
            if (previous != state)
            {
                if (ShouldLog(state) || ShouldLog(previous))
                    log.Information("[收刀暂停] {State}", status);
                previous = state;
            }
        }
        catch (Exception error) { Warn(error); }
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning) return;
        nextWarning = now + 10_000;
        log.Warning(error, "收刀暂停暂时无法读取状态或设置。");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        framework.Update -= Update;
        pause.UnregisterFunc();
        if (framework.IsInFrameworkUpdateThread || framework.IsFrameworkUnloading) adapters.Dispose();
        else _ = framework.RunOnFrameworkThread(adapters.Dispose);
    }
}
