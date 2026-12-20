using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace LocalToolkit.MovementCast;

internal sealed unsafe class ManualTargetGuard : IDisposable
{
    internal const ulong BlockedTarget = ulong.MaxValue;
    private const ulong GameDefaultTarget = 0xE0000000;
    private readonly ICallGateSubscriber<ulong> targetMode;
    private readonly ICallGateSubscriber<bool> automationPaused;
    private readonly ICallGateSubscriber<bool> questRunning;
    private readonly ICallGateProvider<bool> readiness;
    private readonly ICallGateProvider<uint, ulong, bool, Vector3, ulong> routeKnownAction;
    private readonly IClientState client;
    private readonly IFramework framework;
    private readonly ITargetManager targets;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly PartySupport? partySupport;
    private readonly IDalamudPluginInterface pluginInterface;
    private volatile bool ready;
    private long nextWarning;
    private int blocked;
    private int redirected;

    internal ManualTargetGuard(IDalamudPluginInterface pi, IClientState client, IFramework framework,
        ITargetManager targets, IObjectTable objects, IDataManager data, IPluginLog log, PartySupport? partySupport = null)
    {
        this.client = client;
        this.framework = framework;
        this.targets = targets;
        this.objects = objects;
        this.data = data;
        this.log = log;
        this.partySupport = partySupport;
        pluginInterface = pi;
        targetMode = pi.GetIpcSubscriber<ulong>("LocalToolkit.ManualTargetPriority.GetActionTarget");
        automationPaused = pi.GetIpcSubscriber<bool>("LocalToolkit.SheathedAutomation.IsPaused");
        questRunning = pi.GetIpcSubscriber<bool>("Questionable.IsRunning");
        readiness = pi.GetIpcProvider<bool>("MovementCastCoordinator.ManualTargetGuard.RoutingReady");
        routeKnownAction = pi.GetIpcProvider<uint, ulong, bool, Vector3, ulong>(
            "MovementCastCoordinator.ManualTargetGuard.RouteKnownAction");
    }

    internal void Start()
    {
        routeKnownAction.RegisterFunc(RouteKnownAction);
        try
        {
            readiness.RegisterFunc(() => ready);
            ready = true;
        }
        catch
        {
            routeKnownAction.UnregisterFunc();
            throw;
        }
        log.Information("空目标自动循环与手动目标施放接口已就绪。");
    }

    internal int Blocked => Volatile.Read(ref blocked);
    internal int Redirected => Volatile.Read(ref redirected);

    internal string? IdentifySource() => AutomaticSource.Identify(pluginInterface);
    internal bool ShouldPauseAutomaticAction() => IsAutomationPaused() && IdentifySource() != null;

    private bool IsAutomationPaused()
    {
        if (!ready || !framework.IsInFrameworkUpdateThread || !client.IsLoggedIn || client.IsPvP || !automationPaused.HasFunction)
            return false;
        try { return automationPaused.InvokeFunc(); }
        catch (Exception error) { Report(error); return false; }
    }

    internal bool TryRoute(ActionManager* manager, ActionType type, uint actionId, ref ulong target,
        Vector3* location = null)
    {
        if (type != ActionType.Action || !CanRoute())
            return true;

        try
        {
            var locked = targetMode.InvokeFunc();
            if (locked is 0 or BlockedTarget || IdentifySource() is not { } source ||
                (source == "Questionable" && questRunning.HasFunction && questRunning.InvokeFunc()))
                return true;
            if (manager != null && location == null && actionId < 1_000_000)
                actionId = manager->GetAdjustedActionId(actionId);
            var result = Route(actionId, target, locked, location);
            if (result == BlockedTarget)
                return false;
            target = result;
            return true;
        }
        catch (Exception error)
        {
            Report(error);
            return true;
        }
    }

    private ulong RouteKnownAction(uint actionId, ulong target, bool hasLocation, Vector3 position)
    {
        if (IsAutomationPaused()) return BlockedTarget;
        if (!CanRoute())
            return target;
        try
        {
            var locked = targetMode.InvokeFunc();
            return locked is 0 or BlockedTarget ? target : Route(actionId, target, locked, hasLocation ? &position : null);
        }
        catch (Exception error)
        {
            Report(error);
            return BlockedTarget;
        }
    }

    private bool CanRoute() => ready && framework.IsInFrameworkUpdateThread && client.IsLoggedIn &&
                               !client.IsPvP && targetMode.HasFunction;

    private ulong Route(uint actionId, ulong requested, ulong lockId, Vector3* location)
    {
        var row = data.GetExcelSheet<LuminaAction>()?.GetRowOrDefault(actionId);
        if (row is not { } action || !NeedsObject(action))
            return requested;

        if (partySupport?.KeepAllianceHealRecipient(action, requested, lockId) == true)
            return requested;

        if (partySupport?.Active(lockId) == true)
        {
            var routed = partySupport.Route(action, requested, lockId);
            if (routed == BlockedTarget) return Deny();
            if (routed != requested) Interlocked.Increment(ref redirected);
            return routed;
        }

        var target = objects.SearchById(lockId);
        if (target is not { IsTargetable: true } || action.CanTargetHostile && target.IsDead ||
            !ActionManager.CanUseActionOnTarget(actionId, (GameObject*)target.Address))
            return Deny();

        if (action.TargetArea && location != null && action.EffectRange > 0)
        {
            var position = target.Position;
            var distance = Vector2.Distance(new Vector2(location->X, location->Z), new Vector2(position.X, position.Z));
            if (!float.IsFinite(distance) || distance > action.EffectRange + target.HitboxRadius)
                return Deny();
        }

        var actual = requested is 0 or GameDefaultTarget ? targets.Target?.GameObjectId ?? 0 : requested;
        if (actual != lockId)
        {
            if (objects.LocalPlayer is not { } player || ActionManager.GetActionInRangeOrLoS(actionId,
                    (GameObject*)player.Address, (GameObject*)target.Address) != 0)
                return Deny();
            Interlocked.Increment(ref redirected);
        }
        return lockId;
    }

    private static bool NeedsObject(LuminaAction action) => action.CanTargetHostile || action.CanTargetParty ||
        action.CanTargetAlliance || action.CanTargetAlly || action.CanTargetOwnPet || action.CanTargetPartyPet;

    private ulong Deny()
    {
        Interlocked.Increment(ref blocked);
        return BlockedTarget;
    }

    private void Report(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "自动技能的目标检查失败。");
    }

    public void Dispose()
    {
        if (!ready)
            return;
        ready = false;
        readiness.UnregisterFunc();
        routeKnownAction.UnregisterFunc();
    }
}
