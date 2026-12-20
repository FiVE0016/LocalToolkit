using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed class TargetPriorityModule : IDisposable
{
    private const string Command = "/targetpriority";
    private const uint CannotSpecifyTarget = 563;
    private const ulong GameDefaultActionTarget = 0xE0000000;
    private const ulong BlockedActionTarget = ulong.MaxValue;
    private readonly DailyStartup daily;
    private readonly ToolboxPreferences preferences;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly ITargetManager targets;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly Func<bool> automationPaused;
    private readonly Func<bool> castCoordinationEnabled;
    private readonly Func<bool>? combatAssistanceEnabled;
    private readonly ManualTargetState state = new();
    private readonly PveAutoAttack autoAttack;
    private readonly TargetPriorityAdapters adapters;
    private readonly PartySupport partySupport;
    private readonly BossTargetPriorityAdapter bossTarget;
    private readonly BossLoginFollow loginFollow;
    private readonly BossRotationTargetAdapter bossRotation;
    private readonly WrathActionTargetAdapter wrathAction;
    private readonly AutoDutyTargetPriorityAdapter dutyActions;
    private readonly ManualTargetInput? input;
    private readonly ICallGateProvider<ulong> lockedTarget;
    private readonly ICallGateProvider<ulong> actionTarget;
    private readonly ICallGateSubscriber<bool> actionGuardReady;
    private readonly ICallGateSubscriber<bool> lifestreamBusy;
    private readonly ICallGateSubscriber<bool> questRunning;
    private readonly bool registered;
    private volatile bool enabled;
    private volatile bool disposed;
    private volatile string status = "正在检查自动施放保护。";
    private bool gameReady;
    private bool guardReady;
    private uint territory;
    private ulong character;
    private ulong? permittedTargetWrite;
    private long nextCheck;
    private long nextWarning;
    private long nextRestore;

    internal TargetPriorityModule(DailyStartup daily, IDalamudPluginInterface pi, ToolboxPreferences preferences, IGameInteropProvider interop,
        ICommandManager commands, IFramework framework, IClientState client, ICondition condition,
        IObjectTable objects, ITargetManager targets, IDataManager data, IChatGui chat, IPluginLog log, IAddonLifecycle lifecycle, ISigScanner scanner,
        PartySupport partySupport, Func<bool> automationPaused, Func<bool> castCoordinationEnabled, Func<uint, bool> delayBossAction,
        Func<WrathIpcAvailability> wrathIpcAvailability,
        Func<bool>? combatAssistanceEnabled = null, Func<ulong, IEnumerable<ulong>, bool>? pauseForInvincibility = null,
        Func<uint, ulong, IEnumerable<ulong>, ulong>? routeAutomaticAttack = null,
        Func<uint, ulong, bool>? allowFinalWrathAttack = null, Func<ulong, bool>? excludeEnemy = null)
    {
        this.daily = daily;
        this.preferences = preferences;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.data = data;
        this.targets = targets;
        this.chat = chat;
        this.log = log;
        this.partySupport = partySupport;
        this.automationPaused = automationPaused;
        this.castCoordinationEnabled = castCoordinationEnabled;
        this.combatAssistanceEnabled = combatAssistanceEnabled;
        enabled = preferences.Current.ManualTargetPriority;
        adapters = new TargetPriorityAdapters(pi, log, wrathIpcAvailability);
        bossTarget = new BossTargetPriorityAdapter(pi, log);
        loginFollow = new BossLoginFollow(pi, commands, log, client.IsLoggedIn);
        bossRotation = new BossRotationTargetAdapter(pi, log, Capturing, EffectiveActionTarget, RouteBossAction, delayBossAction,
            combatAssistanceEnabled, pauseForInvincibility, routeAutomaticAttack,
            reserveTankInvulnerability: () => gameReady && framework.IsInFrameworkUpdateThread && ReserveTankInvulnerability);
        bossRotation.PartySupport = partySupport;
        bossRotation.ExcludeEnemy = excludeEnemy;
        log.Information("[队友支援] 手动目标优先 {Manual}，队友支援 {Support}。", enabled, PartySupportPriority);
        autoAttack = new(preferences, framework, client, condition, objects, targets, data, log, WriteTarget, automationPaused);
        wrathAction = new WrathActionTargetAdapter(pi, log, allowFinalWrathAttack) { RotationRequested = autoAttack.Requested };
        dutyActions = new AutoDutyTargetPriorityAdapter(pi, log, client, objects, Capturing, TryUseRequiredRouteAction);
        actionGuardReady = pi.GetIpcSubscriber<bool>("MovementCastCoordinator.ManualTargetGuard.RoutingReady");
        lifestreamBusy = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy");
        questRunning = pi.GetIpcSubscriber<bool>("Questionable.IsRunning");
        lockedTarget = pi.GetIpcProvider<ulong>("LocalToolkit.ManualTargetPriority.GetLockedTargetId");
        actionTarget = pi.GetIpcProvider<ulong>("LocalToolkit.ManualTargetPriority.GetActionTarget");

        try
        {
            input = new ManualTargetInput(lifecycle, scanner, interop, framework, log, WatchTargetInput, AllowChange, ApplyManualInput,
                automationPaused, IsBorrowerActive, ApplyBorrowedTarget, () => state.Borrowed == null, pi);
            log.Information("手动目标优先的目标输入接口已就绪。");
            log.Information("[PvE 自动普攻] 开关 {Enabled}，原生普攻与距离接口就绪 {Ready}。", autoAttack.Enabled, PveAutoAttack.NativeReady);
        }
        catch (Exception error)
        {
            log.Warning(error, "手动目标输入识别暂不可用，仍可使用工具箱的锁定和解除按钮。");
        }

        lockedTarget.RegisterFunc(() => enabled && !disposed ? state.Locked : 0);
        try
        {
            actionTarget.RegisterFunc(() => Capturing() ? EffectiveActionTarget() : BlockedActionTarget);
            registered = commands.AddHandler(Command, new CommandInfo(OnCommand)
            {
                HelpMessage = "手动目标优先。支持 on、off、lock、release 和 status。",
            });
            framework.Update += Update;
        }
        catch
        {
            if (registered)
                commands.RemoveHandler(Command);
            actionTarget.UnregisterFunc();
            lockedTarget.UnregisterFunc();
            input?.Dispose();
            dutyActions.Dispose();
            wrathAction.Dispose();
            bossRotation.Dispose();
            bossTarget.Dispose();
            throw;
        }
    }

    internal ToolboxPreferences Preferences => preferences;
    internal string AutoAttackStatus => autoAttack.Status;
    internal PveAttackReceipts AttackReceipts => autoAttack.Receipts;
    internal WrathTankTargetAdapter? AttackFilter { set => autoAttack.Combat = value; }
    internal bool TemporaryAttackTarget(ulong id) => autoAttack.Owns(id);
    internal string? PvpBossStatus => bossTarget.PvpStatus;
    internal string? LoginFollowStatus => loginFollow.Status;
    internal bool Enabled => enabled;
    internal bool PartySupportPriority => preferences.Current.PartySupportPriority;
    internal bool UnlockOnTargetDeath => preferences.Current.UnlockOnTargetDeath;
    internal bool ReserveTankInvulnerability => preferences.Current.ReserveTankInvulnerability;
    internal bool TankInvulnerabilityBossReady => bossRotation.TankInvulnerabilityReady;
    internal MeleePositionalModule? Positionals { set => bossRotation.Positionals = value; }
    internal AoePositionModule? AreaPosition { set => bossRotation.AreaPosition = value; }
    internal LethalTankGuard? Emergency { set => bossRotation.Emergency = value; }
    internal bool TracksManualTargets => Capturing() && input?.Ready == true;
    internal string Status => status;
    internal bool HasBorrowedTarget() => state.Borrowed is { } borrowed && IsBorrowerActive(borrowed.Owner);
    internal ulong ManualCombatLock() => enabled && !disposed && !HasBorrowedTarget() ? state.Locked : 0;

    internal ulong SupportLock() => Capturing() && state.Borrowed == null ? state.Locked : 0;

    internal ulong AttackLock()
    {
        var id = ManualCombatLock();
        return partySupport.Active(id) ? 0 : id;
    }

    internal bool HasManualAttackTarget()
    {
        if (!gameReady)
            return false;
        var id = ManualCombatLock();
        return id != 0 && objects.SearchById(id) is IBattleChara
            { Address: not 0, IsTargetable: true, IsDead: false, CurrentHp: > 0 } enemy &&
            (enemy.StatusFlags & StatusFlags.Hostile) != 0;
    }

    internal bool HasProtectedTarget() => enabled && ((state.Visible != 0 && !partySupport.Active(state.Visible)) || (targets.Target != null &&
        (IsBorrowerActive(TargetBorrower.Lifestream) || IsBorrowerActive(TargetBorrower.Questionable))));

    internal void SetEnabled(bool value) => OnFramework(() =>
    {
        if (value == enabled)
            return;
        preferences.Update(config => config.ManualTargetPriority = value);
        enabled = value;
        if (!value)
        {
            ClearLock(clearGameTarget: false);
            ReleaseAdapters();
        }
        nextCheck = 0;
        nextRestore = 0;
        status = value ? "正在检查自动施放保护。" : "手动目标优先已关闭。";
    });

    internal void SetPartySupportPriority(bool value) => OnFramework(() =>
    {
        preferences.Update(config => config.PartySupportPriority = value);
        nextCheck = 0;
    });

    internal void SetUnlockOnTargetDeath(bool value) =>
        OnFramework(() => preferences.Update(config => config.UnlockOnTargetDeath = value));

    internal void SetReserveTankInvulnerability(bool value) => OnFramework(() =>
    {
        preferences.Update(config => config.ReserveTankInvulnerability = value);
        nextCheck = 0;
        log.Information("[辅助无敌] 无敌技能保留{State}。", value ? "已启用" : "已关闭");
    });

    internal void LockCurrent() => OnFramework(() =>
    {
        var current = targets.Target;
        if (!enabled || !gameReady)
        {
            chat.PrintError("请在游戏内开启手动目标优先。");
            return;
        }
        if (current == null)
        {
            chat.PrintError("请先选中要锁定的目标。");
            return;
        }
        guardReady = TryReadGuard();
        if (!RoutingReady)
        {
            chat.PrintError("BossMod 或移动与咏唱协调的施放保护尚未就绪。");
            return;
        }
        SetLock(current.GameObjectId);
    });

    internal void ReleaseCurrent() => OnFramework(() =>
    {
        autoAttack.Manual(0);
        bossRotation.Positionals?.ManualClear(state.Visible);
        ClearLock(clearGameTarget: true);
    });

    private bool RoutingReady => guardReady || (bossTarget.Ready && bossRotation.Ready);

    private bool Capturing() => enabled && gameReady && !disposed && (RoutingReady && input?.Ready == true || state.Locked != 0);

    private bool WatchTargetInput() => Capturing() || (!disposed && gameReady && autoAttack.Enabled);

    private bool AllowChange(ulong requested, bool manual) => permittedTargetWrite == requested || !Capturing() || state.AllowsChange(requested, manual,
        requested == 0 && state.Visible != 0 && Available(objects.SearchById(state.Visible)));

    private bool IsBorrowerActive(TargetBorrower owner)
    {
        if (!framework.IsInFrameworkUpdateThread || !Capturing()) return false;
        try
        {
            var channel = owner switch
            {
                TargetBorrower.Lifestream => lifestreamBusy,
                TargetBorrower.Questionable => questRunning,
                _ => null,
            };
            return channel is { HasFunction: true } && channel.InvokeFunc();
        }
        catch (Exception error) { Report(error); return false; }
    }

    private ulong EffectiveActionTarget() => state.Borrowed is { Owner: TargetBorrower.Questionable } quest &&
        IsBorrowerActive(quest.Owner) ? quest.Id : state.Locked;

    private void ApplyBorrowedTarget(TargetBorrower owner, ulong id)
    {
        if (state.Borrowed?.Owner != owner)
            log.Information("[手动目标优先] {Plugin} 正在使用任务或传送目标。", BorrowerName(owner));
        state.Borrow(owner, id);
        nextCheck = 0;
        nextRestore = 0;
    }

    private static string BorrowerName(TargetBorrower owner) => owner == TargetBorrower.Lifestream ? "Lifestream" : "QST";

    private void ApplyManualInput(ulong id)
    {
        autoAttack.Manual(id);
        if (!Capturing()) return;
        if (id == 0)
        {
            bossRotation.Positionals?.ManualClear(state.Visible);
            if (state.Locked != 0 || state.Borrowed != null)
                ClearLock(clearGameTarget: false);
        }
        else
            SetLock(id);
    }

    private void SetLock(ulong id)
    {
        if (autoAttack.Owns(id)) autoAttack.Manual(id);
        bossRotation.Positionals?.ManualSelect(id);
        if (id == 0 || (!RoutingReady && state.Locked == 0) || (state.Locked == id && state.Borrowed == null))
            return;
        state.Select(id);
        nextCheck = 0;
        nextRestore = 0;
        var selected = objects.SearchById(id);
        status = selected == null ? "等待锁定目标进入可用状态。" : $"已锁定 {selected.Name}，正在协调自动施放。";
    }

    private void ClearLock(bool clearGameTarget) => FinishRelease(state.Release(), clearGameTarget);

    private void FinishRelease(ulong previous, bool clearGameTarget)
    {
        if (clearGameTarget && (previous == 0 || targets.Target?.GameObjectId == previous))
            targets.Target = null;
        nextCheck = 0;
        nextRestore = 0;
        status = enabled ? "空目标自动循环。" : "手动目标优先已关闭。";
    }

    private void Update(IFramework _)
    {
        if (disposed)
            return;
        try
        {
            var loggedIn = client.IsLoggedIn;
            var pvp = loggedIn && client.IsPvP;
            var ready = daily.Ready;
            var config = preferences.Current;
            bossTarget.UpdatePvp(ready && pvp && config.PauseBossTargetInPvp);
            loginFollow.Update(config.BossFollowSelfOnLogin, loggedIn, ready && !pvp && client.TerritoryType != 0 &&
                !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51]);
            if (!ready)
            {
                autoAttack.Update(false, 0, false, false);
                return;
            }

            var player = objects.LocalPlayer;
            gameReady = loggedIn && !pvp && player is { IsDead: false } &&
                        !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51];
            var playerId = player?.GameObjectId ?? 0;
            if ((state.Locked != 0 || state.Borrowed != null) &&
                (territory != client.TerritoryType || character != playerId || player is { IsDead: true }))
                ClearLock(clearGameTarget: false);
            territory = client.TerritoryType;
            character = playerId;
            autoAttack.Update(gameReady, state.Locked, state.Borrowed != null, input?.Ready == true);

            // Release only the matching hostile. Do not clear a new target, an ally or a quest interaction.
            if (gameReady && condition[ConditionFlag.InCombat] && state.Borrowed == null &&
                bossRotation.ExcludeEnemy is { } exclude)
            {
                var idToCheck = state.Locked != 0 ? state.Locked : targets.Target?.GameObjectId ?? 0;
                if (idToCheck != 0 && objects.SearchById(idToCheck) is { IsDead: false } &&
                    exclude(idToCheck) && !automationPaused())
                {
                    if (state.Locked != 0) ClearLock(clearGameTarget: true);
                    else if (targets.Target?.GameObjectId == idToCheck) WriteTarget(null);
                }
            }

            if (!enabled)
            {
                if (gameReady && (ReserveTankInvulnerability || castCoordinationEnabled() || combatAssistanceEnabled?.Invoke() == true ||
                    bossRotation.Positionals?.Enabled == true || bossRotation.AreaPosition?.Enabled == true ||
                    bossRotation.Emergency?.WatchBoss == true))
                    bossRotation.Refresh();
                RefreshWrathAction(manualRoute: false);
                status = "手动目标优先已关闭。";
                return;
            }
            if (!gameReady)
            {
                ReleaseAdapters();
                nextCheck = 0;
                status = "等待可操作的 PvE 场景。";
                return;
            }

            var now = Environment.TickCount64;
            if (state.Borrowed is { } borrowed && !IsBorrowerActive(borrowed.Owner))
            {
                state.EndBorrow();
                nextCheck = 0;
                var restoreId = state.Locked;
                RestoreVisibleTarget(restoreId, restoreId == 0 ? null : objects.SearchById(restoreId), now);
                log.Information("[手动目标优先] {Plugin} 的目标交还给手动目标规则。", BorrowerName(borrowed.Owner));
            }

            var id = state.Locked;
            var selected = id == 0 ? null : objects.SearchById(id);
            var confirmedDead = selected is { IsDead: true } && selected.GameObjectId == id;
            if (state.TryReleaseOnDeath(id, confirmedDead, UnlockOnTargetDeath))
            {
                FinishRelease(id, clearGameTarget: true);
                log.Debug("已确认锁定目标死亡，恢复空目标自动循环。");
                return;
            }

            var targetMissing = id != 0 && (selected == null || targets.Target == null);
            var hostile = selected is IBattleChara { IsDead: false } battle && (battle.StatusFlags & StatusFlags.Hostile) != 0
                ? (battle.StatusFlags & StatusFlags.InCombat) != 0 : (bool?)null;
            var release = state.ObserveLock(id, targetMissing, hostile, now);
            if (release != ManualLockRelease.None)
            {
                FinishRelease(id, clearGameTarget: true);
                log.Information("[手动目标优先] {Reason}，恢复空目标自动循环。",
                    release == ManualLockRelease.EnemyDisengaged ? "锁定敌人已脱战" : "锁定目标已丢失");
                id = 0;
                selected = null;
            }

            if (Capturing() && now >= nextRestore && (!targetMissing || state.Borrowed != null))
            {
                var visible = state.Visible;
                RestoreVisibleTarget(visible, visible == id ? selected : objects.SearchById(visible), now);
            }
            if (now < nextCheck)
                return;
            nextCheck = now + 500;
            guardReady = TryReadGuard();
            var bossProblem = bossTarget.Refresh();
            var bossRotationProblem = bossRotation.Refresh();
            if (!Capturing())
            {
                ReleaseAdapters();
                RefreshWrathAction(manualRoute: false);
                status = RoutingReady ? "手动输入识别暂不可用。可使用「锁定当前目标」。" :
                    string.Concat("等待 BossMod 或移动与咏唱协调的自动施放接口。", bossProblem, bossRotationProblem);
                return;
            }

            bossTarget.SetSuppression(true);
            var wrathActionProblem = RefreshWrathAction(guardReady);
            var dutyProblem = dutyActions.Hold();
            var actionTargetId = EffectiveActionTarget();
            var supporting = partySupport.Active(actionTargetId);
            var focusHeal = supporting && partySupport.CanFocusHeal(actionTargetId);
            var allianceEnemy = guardReady && partySupport.IsAllianceEnemyLock(actionTargetId);
            var wrathProblem = guardReady
                ? adapters.Apply(supporting && !focusHeal ? 0 : actionTargetId, focusHeal, allianceEnemy)
                : null;
            if (!guardReady) adapters.Release();
            var label = selected?.Name.ToString();
            var stateText = state.Borrowed is { } temporary ? $"{BorrowerName(temporary.Owner)} 正在使用任务或传送目标。"
                : id == 0 && autoAttack.Owns(targets.Target?.GameObjectId ?? 0) ? "普攻暂选敌人。手动选择即可接管。"
                : id == 0 ? "空目标自动循环。手动选择即可接管。"
                : supporting ? $"队友支援 · {label}。攻击自动选敌。"
                : Available(selected) ? $"锁定中 · {label}。"
                : $"等待锁定目标可用{(string.IsNullOrEmpty(label) ? "" : $" · {label}")}。";
            status = string.Concat(stateText, !RoutingReady ? "施放保护连接暂不可用。" : null,
                input?.Ready == true ? null : "手动输入识别暂不可用。", bossProblem, bossRotationProblem,
                wrathActionProblem, wrathProblem, dutyProblem);
        }
        catch (Exception error) { Report(error); }
    }

    private void RestoreVisibleTarget(ulong id, IGameObject? selected, long now)
    {
        nextRestore = now + 100;
        var current = targets.Target;
        if (id == 0 && autoAttack.Owns(current?.GameObjectId ?? 0)) return;
        if ((current?.GameObjectId ?? 0) == id)
            return;
        if (Available(selected))
            WriteTarget(selected);
        else if (current != null)
            WriteTarget(null);
    }

    private void ReleaseAdapters()
    {
        bossTarget.Release();
        wrathAction.Release();
        dutyActions.Release();
        adapters.Release();
    }

    private string? RefreshWrathAction(bool manualRoute)
    {
        if (gameReady && (manualRoute || combatAssistanceEnabled?.Invoke() == true || autoAttack.Enabled))
            return wrathAction.Hold(manualRoute);
        wrathAction.Release();
        return null;
    }

    private unsafe ulong RouteBossAction(uint actionId, ulong requested, Vector3 position)
    {
        if (!framework.IsInFrameworkUpdateThread || !Capturing() || automationPaused())
            return BlockedActionTarget;

        var lockedId = EffectiveActionTarget();
        var row = data.GetExcelSheet<LuminaAction>()?.GetRowOrDefault(actionId);
        if (lockedId == 0 || row is not { } action || !(action.CanTargetHostile || action.CanTargetParty ||
            action.CanTargetAlliance || action.CanTargetAlly || action.CanTargetOwnPet || action.CanTargetPartyPet))
            return requested;

        if (partySupport.Active(lockedId))
            return partySupport.Route(action, requested, lockedId);

        if (objects.SearchById(lockedId) is not { IsTargetable: true } target || target.Address == 0 ||
            (action.CanTargetHostile && target.IsDead) || !ActionManager.CanUseActionOnTarget(actionId, (GameObject*)target.Address))
            return BlockedActionTarget;

        if (action.TargetArea && action.EffectRange > 0)
        {
            var distance = Vector2.Distance(new(position.X, position.Z), new(target.Position.X, target.Position.Z));
            if (!float.IsFinite(distance) || distance > action.EffectRange + target.HitboxRadius)
                return BlockedActionTarget;
        }

        var actual = requested is 0 or GameDefaultActionTarget ? targets.Target?.GameObjectId ?? 0 : requested;
        if (actual != lockedId && (objects.LocalPlayer is not { } player || player.Address == 0 ||
            ActionManager.GetActionInRangeOrLoS(actionId, (GameObject*)player.Address, (GameObject*)target.Address) != 0))
            return BlockedActionTarget;

        return lockedId;
    }

    private unsafe bool TryUseRequiredRouteAction(uint actionId, ulong targetId)
    {
        if (!Capturing() || !framework.IsInFrameworkUpdateThread || automationPaused() || objects.SearchById(targetId) is not { } target ||
            !Available(target))
            return false;
        var manager = ActionManager.Instance();
        if (manager == null)
            return false;

        var adjusted = manager->GetAdjustedActionId(actionId);
        if (!ActionManager.CanUseActionOnTarget(adjusted, (GameObject*)target.Address))
            return false;

        var result = manager->GetActionStatus(ActionType.Action, adjusted, targetId);
        if (result == 0)
            return manager->UseAction(ActionType.Action, actionId, targetId);

        if (result != CannotSpecifyTarget || targets.Target?.GameObjectId == targetId ||
            objects.LocalPlayer is not { } player ||
            ActionManager.GetActionInRangeOrLoS(adjusted, (GameObject*)player.Address, (GameObject*)target.Address) != 0)
            return false;

        try
        {
            WriteTarget(target);
            if (targets.Target?.GameObjectId != targetId || manager->GetActionStatus(ActionType.Action, adjusted, targetId) != 0)
                return false;
            return manager->UseAction(ActionType.Action, actionId, targetId);
        }
        finally
        {
            var visible = state.Visible;
            var restore = visible == 0 ? null : objects.SearchById(visible);
            WriteTarget(Available(restore) ? restore : null);
        }
    }

    private void WriteTarget(IGameObject? target)
    {
        var previous = permittedTargetWrite;
        permittedTargetWrite = target?.GameObjectId ?? 0;
        try { targets.Target = target; }
        finally { permittedTargetWrite = previous; }
    }

    private static bool Available(IGameObject? target) => target is { IsTargetable: true, IsDead: false };

    private bool TryReadGuard()
    {
        try { return actionGuardReady.HasFunction && actionGuardReady.InvokeFunc(); }
        catch (Exception error) { Report(error); return false; }
    }

    private void OnCommand(string _, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "on": SetEnabled(true); break;
            case "off": SetEnabled(false); break;
            case "lock": LockCurrent(); break;
            case "release": ReleaseCurrent(); break;
            case "":
            case "status": chat.Print(Status); break;
            default: chat.Print("用法 /targetpriority [on|off|lock|release|status]"); break;
        }
    }

    private void OnFramework(Action action) => _ = framework.RunOnFrameworkThread(() =>
    {
        if (disposed)
            return;
        try { action(); }
        catch (Exception error)
        {
            Report(error);
            chat.PrintError("手动目标设置操作失败，请查看卫月日志。");
        }
    });

    private void Report(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "手动目标优先处理失败。");
    }

    public void Dispose()
    {
        disposed = true;
        autoAttack.Stop();
        state.Release();
        framework.Update -= Update;
        if (registered)
            commands.RemoveHandler(Command);
        actionTarget.UnregisterFunc();
        lockedTarget.UnregisterFunc();
        input?.Dispose();
        dutyActions.Dispose();
        wrathAction.Dispose();
        bossRotation.Dispose();
        bossTarget.Dispose();
        if (framework.IsInFrameworkUpdateThread)
            adapters.Release();
        else if (!framework.IsFrameworkUnloading)
            _ = framework.RunOnFrameworkThread(adapters.Release);
    }
}
