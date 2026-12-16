using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace LocalToolkit;

internal sealed unsafe class PlayerUtilityModule : IDisposable
{
    private const uint SprintGeneralAction = 4;
    private const ulong NoTarget = 0xE0000000;
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly DutyStanceActivation stanceActivation = new();
    private long nextPoll;
    private long nextSprint;
    private bool errorReported;
    private volatile bool disposed;

    internal PlayerUtilityModule(ToolboxPreferences preferences, IFramework framework, IClientState client,
        ICondition condition, IObjectTable objects, IPluginLog log)
    {
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.log = log;
        framework.Update += Update;
        log.Information("[盾姿与冲刺] 功能已就绪。");
    }

    internal bool AutoTankStance => preferences.Current.AutoTankStanceOnDutyEntry;
    internal bool AutoSprint => preferences.Current.AutoSprint;
    internal bool SprintOnlyWhenSheathed => preferences.Current.AutoSprintOnlyWhenSheathed;
    internal void SetAutoTankStance(bool value) => preferences.Update(config => config.AutoTankStanceOnDutyEntry = value);
    internal void SetAutoSprint(bool value) => preferences.Update(config => config.AutoSprint = value);
    internal void SetSprintOnlyWhenSheathed(bool value) => preferences.Update(config => config.AutoSprintOnlyWhenSheathed = value);

    private void Update(IFramework _)
    {
        if (disposed)
            return;
        var settings = preferences.Current;
        if (!settings.AutoTankStanceOnDutyEntry && !settings.AutoSprint)
        {
            stanceActivation.Reset();
            return;
        }
        var now = Environment.TickCount64;
        if (now < nextPoll)
            return;
        nextPoll = now + 100;

        try
        {
            if (!client.IsLoggedIn || client.IsPvP)
            {
                stanceActivation.Reset();
                return;
            }
            if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51])
                return;
            var inDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] ||
                condition[ConditionFlag.BoundByDuty95];
            if (!settings.AutoTankStanceOnDutyEntry || !inDuty)
                stanceActivation.Reset();
            if (objects.LocalPlayer is not { Address: not 0, IsDead: false } player ||
                condition[ConditionFlag.Casting] || condition[ConditionFlag.WatchingCutscene] ||
                condition[ConditionFlag.WatchingCutscene78] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                ActionManager.MemberFunctionPointers.UseAction == null || ActionManager.MemberFunctionPointers.GetActionStatus == null)
                return;

            var manager = ActionManager.Instance();
            if (manager == null)
                return;
            if (settings.AutoTankStanceOnDutyEntry && inDuty && TryActivateStance(player, manager, now))
                return;
            if (!settings.AutoSprint || now < nextSprint || manager->ActionQueued || manager->AnimationLock > 0)
                return;

            var map = AgentMap.Instance();
            if (map == null || !CanAutoSprint(condition[ConditionFlag.InCombat], map->IsPlayerMoving,
                    settings.AutoSprintOnlyWhenSheathed, ((Character*)player.Address)->IsWeaponDrawn) ||
                manager->GetActionStatus(ActionType.GeneralAction, SprintGeneralAction, NoTarget) != 0)
                return;

            nextSprint = now + 1_000;
            if (manager->UseAction(ActionType.GeneralAction, SprintGeneralAction, NoTarget))
                log.Debug("[盾姿与冲刺] 已提交冲刺。");
        }
        catch (Exception error)
        {
            if (!errorReported)
            {
                errorReported = true;
                log.Warning(error, "[盾姿与冲刺] 暂时无法检查技能状态。");
            }
        }
    }

    private static bool CanAutoSprint(bool inCombat, bool moving, bool sheathedOnly, bool weaponDrawn) =>
        !inCombat && moving && (!sheathedOnly || !weaponDrawn);

    private bool TryActivateStance(IPlayerCharacter player, ActionManager* manager, long now)
    {
        if (!TankActions.TryGetStance(player.ClassJob.RowId, out var stance))
        {
            stanceActivation.Reset();
            return false;
        }
        if (!stanceActivation.NeedsActivation(player.GameObjectId, client.TerritoryType, stance.ActionId,
                TankActions.HasStance(player, stance), now))
            return false;
        if (manager->ActionQueued || manager->AnimationLock > 0 ||
            ActionManager.MemberFunctionPointers.GetAdjustedActionId == null ||
            manager->GetAdjustedActionId(stance.ActionId) != stance.ActionId ||
            manager->GetActionStatus(ActionType.Action, stance.ActionId, NoTarget) != 0)
            return false;

        stanceActivation.WaitForReply(now);
        if (!manager->UseAction(ActionType.Action, stance.ActionId, NoTarget))
            return false;
        log.Information("[盾姿与冲刺] 已提交副本盾姿 {ActionId}。", stance.ActionId);
        return true;
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
    }
}
