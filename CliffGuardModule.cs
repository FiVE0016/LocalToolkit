using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using EventObject = FFXIVClientStructs.FFXIV.Client.Game.Object.EventObject;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using ActionManager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace LocalToolkit;

internal sealed unsafe partial class CliffGuardModule : IDisposable
{
    // Same ground input callback as BossMod, WrathCombo and vnavmesh on CN API 15.
    // Always call the rest of the chain. Only the returned horizontal translation can be vetoed.
    private const string GroundInput = "E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D";
    private delegate void ReadWalk(void* controller, float* left, float* forward, float* turn, byte* strafe, byte* extra, byte additive);
    private readonly IFramework framework;
    private readonly IGameInteropProvider interop;
    private readonly IGameConfig gameConfig;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Func<bool> skillGuardReady;
    private Hook<ReadWalk>? hook;
    private volatile bool disposed;
    private bool failed, legacy, ready;
    private uint territory;
    private uint reportedUnsupported;
    private long nextFloorCheck;
    private ushort holes;
    private int observedTiles = -1;
    private int ozmaSlot = -1;
    private string? floorName;
    private bool lowerDeck;
    private CliffArena arena;
    private long lastBlock;
    private bool manualBlock;
    private Vector2? direction;
    private long directionAt, lastDash, dashRetryAt, nextDashLog, nextWalkLog;
    private bool reportDash, reportWalk;
    private uint lastDashId;
    private int blocked;
    internal ToolboxPreferences Preferences { get; }
    internal string Status { get; private set; } = "悬崖保护已关闭。";
    internal string DashStatus => !skillGuardReady() ? "等待工具箱内置技能接口。独立版移动与咏唱协调运行时无法拦截技能。" :
        Environment.TickCount64 < dashRetryAt ? "位移预测接口暂不可用。" :
        lastDashId != 0 && Environment.TickCount64 - lastDash < 4_000 ? $"已阻止落点危险的位移技能（{lastDashId}）。" :
        statusFailed ? "技能可用性检查未接入，仍在请求和执行时检查落点。" :
        "按方向位移的技能落点危险时暂时禁用。目标和地面位移按实际落点检查。";
    internal string? FloorStatus { get; private set; }

    internal CliffGuardModule(ToolboxPreferences preferences, IFramework framework, IGameInteropProvider interop,
        IGameConfig gameConfig, IClientState client, ICondition condition, IObjectTable objects, IPluginLog log,
        IDataManager data, Func<bool> skillGuardReady)
    {
        Preferences = preferences;
        this.framework = framework;
        this.interop = interop;
        this.gameConfig = gameConfig;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.data = data;
        this.log = log;
        this.skillGuardReady = skillGuardReady;
        if (preferences.Current is { CliffGuard: true } config)
        {
            log.Information("[悬崖保护] 已开启。非战斗 {Outside}，手动移动 {Manual}，位移技能 {Dash}。",
                config.CliffGuardOutOfCombat, config.CliffGuardManual, config.CliffGuardDash);
            if (config.CliffGuardDash)
                log.Information("[悬崖保护] 回避跳跃（94）预测方向 {Direction}。", DirectionName(config.DirectionFor(94)));
        }
        framework.Update += Update;
    }

    private void Update(IFramework _)
    {
        ready = false;
        unavailableDashes = 0;
        if (disposed || framework.IsFrameworkUnloading) return;
        try
        {
            if (!Preferences.Current.CliffGuard)
            {
                Release();
                failed = false;
                blocked = 0;
                Status = "悬崖保护已关闭。";
                return;
            }
            if (failed)
            {
                Release();
                Status = "移动接口不可用，暂停保护。关闭后重新开启可重试。";
                return;
            }
            var zone = client.TerritoryType;
            var pve = client.IsLoggedIn && !client.IsPvP;
            var probe = pve && Preferences.Current.CliffGuardProbe && condition[ConditionFlag.BoundByDuty] &&
                IsProbeDuty(zone);
            if (!pve || !probe && CliffArena.For(zone) == null)
            {
                Release();
                Status = "当前区域未适配，移动和技能均不拦截。";
                if (client.IsLoggedIn && !client.IsPvP && condition[ConditionFlag.BoundByDuty] &&
                    condition[ConditionFlag.InCombat] && reportedUnsupported != client.TerritoryType)
                {
                    reportedUnsupported = client.TerritoryType;
                    log.Information("[悬崖保护] 副本区域 {Territory} 未适配，未启用拦截。", reportedUnsupported);
                }
                return;
            }
            if (territory != zone || probeRequested != probe)
            {
                territory = zone;
                probeRequested = probe;
                reportedUnsupported = 0;
                ResetFloor();
                lastBlock = lastDash = nextDashLog = nextWalkLog = 0;
                direction = null;
                reportWalk = reportDash = false;
                lastDashId = 0;
                blocked = 0;
                log.Information("[悬崖保护] 区域 {Territory} 固定边界 {Bounds}，地面探测 {Probe}。",
                    territory, CliffArena.For(zone).HasValue, probe);
            }
            // Report from the framework update, never while deciding the result of a native action.
            var now = Environment.TickCount64;
            if (reportDash && now >= nextDashLog)
            {
                reportDash = false;
                nextDashLog = now + 15_000;
                if (now - lastDash < 1_000)
                    log.Information("[悬崖保护] 已拦截落点危险的位移技能 {Action}。", lastDashId);
            }
            if (reportWalk && now >= nextWalkLog)
            {
                reportWalk = false;
                nextWalkLog = now + 15_000;
                if (now - lastBlock < 1_000)
                    log.Information("[悬崖保护] 已拦截朝外的{Input}移动。", manualBlock ? "手动" : "自动");
            }
            if (!gameConfig.UiControl.TryGetUInt("MoveMode", out var mode) || mode > 1)
            {
                Status = "未能确认移动模式，暂停保护。";
                return;
            }
            legacy = mode == 1;
            if (!Preferences.Current.CliffGuardDash || !skillGuardReady()) ReleaseStatus();
            if (hook == null)
            {
                hook = interop.HookFromSignature<ReadWalk>(GroundInput, Filter);
                hook.Enable();
                log.Information("[悬崖保护] 副本区域 {Territory} 已接入地面移动。", territory);
            }
            var activePhase = PhaseAllowed;
            if (!activePhase || condition[ConditionFlag.BetweenAreas] ||
                condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.Mounted] ||
                condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
            {
                ResetFloor();
                Status = !activePhase ? "已识别副本，等待进入战斗。可勾选「非战斗时也生效」。" :
                    "已识别副本，等待角色恢复可操作状态。";
                return;
            }
            if (!PrepareGround(player.Position, now) || !UpdateFloor(player.Position, now)) return;
            foreach (var status in player.StatusList)
                if (status.StatusId is 1422 or 2936 or 3694 or 3909)
                {
                    Status = "强制改变移动方向期间暂停。";
                    return;
                }
            ready = true;
            if (Preferences.Current.CliffGuardDash && skillGuardReady() && now >= dashRetryAt)
                RefreshStatus(player.Position, player.Rotation, player.ClassJob.RowId);
            if (now - lastBlock < 1500 && blocked > 0)
                Status = manualBlock ? "已拦截一次危险的手动移动。" : "已拦截一次危险的自动移动。";
            else if (condition[ConditionFlag.InCombat])
                Status = Preferences.Current.CliffGuardManual ? "正在检查自动和手动地面移动。" : "正在检查自动地面移动。";
            else
                Status = Preferences.Current.CliffGuardManual ? "非战斗中，正在检查自动和手动地面移动。" : "非战斗中，正在检查自动地面移动。";
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void ResetFloor()
    {
        nextFloorCheck = 0;
        sample = null;
        observedTiles = -1;
        ozmaSlot = -1;
        holes = 0;
        floorName = null;
        FloorStatus = null;
        direction = null;
    }

    private bool UpdateFloor(Vector3 position, long now)
    {
        if (probeRequested && !CliffArena.For(territory).HasValue)
        {
            arena = default;
            return sample != null;
        }
        if (territory == OzmaFloor.Territory)
        {
            if (!OzmaFloor.OnDeck(position) || !FindOzma(now))
            {
                direction = null;
                FloorStatus = floorName = null;
                Status = "仅在奥兹玛存活且角色位于主场地时保护。";
                return false;
            }
            if (floorName == null)
            {
                floorName = "奥兹玛";
                FloorStatus = "正在检查奥兹玛圆环内外缘和三座平台，包括开战前。";
                log.Information("[悬崖保护] 已识别奥兹玛主场地，开始检查圆环和平台。");
            }
            arena = OzmaFloor.Arena;
            return true;
        }
        var lowerGrid = ShinryuFloor.HasGrid(territory) && ShinryuFloor.IsLower(position.Y);
        if (lowerGrid && now >= nextFloorCheck)
        {
            nextFloorCheck = now + 50;
            var floor = new ShinryuFloor();
            foreach (var obj in objects.EventObjects)
            {
                if (obj.ObjectKind != ObjectKind.EventObj || obj.BaseId != ShinryuFloor.PlatformId || obj.Address == 0) continue;
                var tile = (EventObject*)obj.Address;
                floor.Observe(tile->LayoutId, obj.Position, tile->SharedTimelineState);
            }
            if (observedTiles != floor.Observed || holes != floor.Holes)
            {
                observedTiles = floor.Observed;
                holes = floor.Holes;
                FloorStatus = observedTiles == 0 ? "神龙下层未识别到地板，仅检查平台外沿。" :
                    $"神龙下层已识别 {observedTiles}/9 格，确认缺失 {BitOperations.PopCount((uint)holes)} 格。" +
                    (observedTiles < 9 ? "未识别的格子不拦截。" : "");
                log.Information("[悬崖保护] 神龙下层已识别 {Observed}/9 格，确认缺失 {Missing} 格，缺口位图 {Mask}。",
                    observedTiles, BitOperations.PopCount((uint)holes), holes);
            }
        }
        if (!lowerGrid && observedTiles >= 0) ResetFloor();
        if (ShinryuFloor.Resolve(territory, position, holes) is not { } current)
        {
            direction = null;
            FloorStatus = floorName = null;
            Status = "换台或离开已确认的台面，暂停拦截。";
            return false;
        }
        if (ShinryuFloor.IsShinryu(territory))
        {
            lowerDeck = ShinryuFloor.IsLower(position.Y);
            var name = lowerDeck ? "下层" : current.Z == -80 ? "上层小台" : "上层大台";
            if (floorName != name)
            {
                floorName = name;
                if (!lowerGrid) FloorStatus = $"神龙{name}正在检查平台外沿。";
                direction = null;
                log.Information("[悬崖保护] 神龙区域 {Territory} 已识别{Platform}。", territory, name);
            }
        }
        arena = current;
        return true;
    }

    // Use the same live option for frame preparation, walk inputs and queued skills.
    // Ozma still requires a live boss and the correct deck, even outside combat.
    private bool PhaseAllowed => CliffGuardPolicy.AllowsPhase(territory, condition[ConditionFlag.InCombat],
        Preferences.Current.CliffGuardOutOfCombat);

    private bool LiveOzma => ozmaSlot >= 0 && objects[ozmaSlot] is
        { ObjectKind: ObjectKind.BattleNpc, BaseId: OzmaFloor.BossId } boss &&
        OzmaFloor.IsBoss(boss.BaseId, boss.Position, boss.IsDead);

    private bool FindOzma(long now)
    {
        if (LiveOzma) return true;
        ozmaSlot = -1;
        if (now < nextFloorCheck) return false;
        nextFloorCheck = now + 100;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj.ObjectKind != ObjectKind.BattleNpc || obj.BaseId != OzmaFloor.BossId ||
                !OzmaFloor.IsBoss(obj.BaseId, obj.Position, obj.IsDead)) continue;
            ozmaSlot = obj.ObjectIndex;
            return true;
        }
        return false;
    }

    private bool OnCurrentFloor(Vector3 p) => territory switch
    {
        OzmaFloor.Territory => OzmaFloor.OnDeck(p) && LiveOzma,
        _ when ShinryuFloor.IsShinryu(territory) => ShinryuFloor.Resolve(territory, p, holes) == arena && ShinryuFloor.IsLower(p.Y) == lowerDeck,
        _ => true,
    };

    private void Filter(void* controller, float* left, float* forward, float* turn, byte* strafe, byte* extra, byte additive)
    {
        hook!.Original(controller, left, forward, turn, strafe, extra, additive);
        if (disposed || !ready || additive != 0 || controller == null || left == null || forward == null) return;
        direction = null;
        if (*left == 0f && *forward == 0f) return;
        try
        {
            var config = Preferences.Current;
            if (!framework.IsInFrameworkUpdateThread || territory != client.TerritoryType ||
                !PhaseAllowed || client.IsPvP ||
                objects.LocalPlayer is not { IsDead: false, Address: not 0 } player) return;
            var p = player.Position;
            if (!OnCurrentFloor(p)) return;
            var dx = p.X - arena.X;
            var dz = p.Z - arena.Z;
            var interior = arena.Size - 1;
            var interiorPoint = sample == null && !arena.IsOzma && arena.BrokenTiles == 0 && (arena.Circle ? dx * dx + dz * dz < interior * interior :
                MathF.Abs(dx) < interior && MathF.Abs(dz) < arena.SizeZ - 1);
            if (interiorPoint && !config.CliffGuardDash) return;
            var heading = player.Rotation;
            if (legacy)
            {
                var cameras = CameraManager.Instance();
                if (cameras == null) return;
                var camera = cameras->GetActiveCamera();
                if (camera == null) return;
                heading = camera->DirH + MathF.PI;
            }
            var step = CliffGuardPolicy.WorldDirection(*left, *forward, heading);
            if (config.CliffGuardDash && step.LengthSquared() is > 0.0001f and < 5)
            {
                direction = Vector2.Normalize(step);
                directionAt = Environment.TickCount64;
            }
            if (interiorPoint) return;
            var manual = CombatApproach.ManualMovement(includeInterrupts: false) || InputManager.IsAutoRunning();
            if (!CliffGuardPolicy.ShouldCheck(config.CliffGuard, config.CliffGuardManual, manual, additive != 0) ||
                !CliffGuardPolicy.WouldLeave(arena, new(p.X, p.Z), step, (float)framework.UpdateDelta.TotalSeconds, p.Y, sample)) return;
            *left = *forward = 0;
            var now = Environment.TickCount64;
            if (blocked == 0 || now - lastBlock > 350) blocked++;
            lastBlock = now;
            reportWalk = now >= nextWalkLog;
            manualBlock = manual;
        }
        catch (Exception ex) { Fail(ex); }
    }

    // Called after target routing and again for actual execution, including queued and ground actions.
    internal bool BlockDash(ActionManager* manager, ActionType type, uint action, ulong targetId, Vector3* ground, bool executing)
    {
        if (disposed || !ready || type != ActionType.Action || manager == null || action is 0 or >= 1_000_000 ||
            Preferences.Current is not { CliffGuard: true, CliffGuardDash: true } ||
            !CliffDash.CanPredict(action, executing)) return false;
        var now = Environment.TickCount64;
        try
        {
            if (now < dashRetryAt || !framework.IsInFrameworkUpdateThread || client.IsPvP ||
                territory != client.TerritoryType || !PhaseAllowed ||
                objects.LocalPlayer is not { IsDead: false, Address: not 0 } player) return false;
            // A transformed button can now resolve to a non-dash. Recheck the
            // actual action and the latest camera again when the queue fires.
            if (!executing && manager->GetAdjustedActionId(action) != action) return false;
            var position = player.Position;
            if (!OnCurrentFloor(position)) return false;
            var origin = new Vector2(position.X, position.Z);
            Vector2? target = null;
            var landingProbe = sample;
            if (CliffDash.UsesTarget(action) && targetId is not (0 or 0xE0000000) && targetId != player.GameObjectId &&
                objects.SearchById(targetId) is { IsTargetable: true, IsDead: false } actor)
            {
                var t = actor.Position;
                if (CliffDash.IsTargetDash(action) && MathF.Abs(position.Y - t.Y) > 1) landingProbe = null;
                if (ShinryuFloor.IsShinryu(territory) && CliffDash.IsTargetDash(action) &&
                    !ShinryuFloor.SameDeck(position.Y, t.Y)) return false;
                var center = new Vector2(t.X, t.Z);
                target = CliffDash.IsTargetDash(action)
                    ? CliffDash.TargetContact(origin, center, player.HitboxRadius, actor.HitboxRadius)
                    : center;
            }
            Vector2? point = null;
            if (ground != null && CliffDash.UsesGround(action))
            {
                if (ShinryuFloor.IsShinryu(territory) && !ShinryuFloor.SameDeck(position.Y, ground->Y)) return false;
                if (MathF.Abs(position.Y - ground->Y) > 1) landingProbe = null;
                point = new(ground->X, ground->Z);
            }
            var mode = Preferences.Current.DirectionFor(action);
            if (!CliffGuardPolicy.WouldDashOut(arena, action, origin, player.Rotation, target, point,
                now - directionAt <= 80 ? direction : null, mode, UsesCamera(mode) ? CameraAzimuth() : null,
                position.Y, landingProbe))
                return false;
            lastDashId = action;
            lastDash = now;
            reportDash = now >= nextDashLog;
            return true;
        }
        catch (Exception ex)
        {
            dashRetryAt = now + 10_000;
            log.Warning("[悬崖保护] 位移预测暂停。{Error}", DiagnosticPrivacy.Error(ex));
            return false;
        }
    }

    private void Fail(Exception ex)
    {
        ready = false;
        unavailableDashes = 0;
        if (failed) return;
        failed = true;
        log.Warning("[悬崖保护] 已停止检查地面输入。{Error}", DiagnosticPrivacy.Error(ex));
    }

    private void Release()
    {
        ready = false;
        ReleaseStatus();
        if (territory != 0) ResetFloor();
        territory = 0;
        probeRequested = false;
        direction = null;
        lastDashId = 0;
        hook?.Dispose();
        hook = null;
    }

    public void Dispose()
    {
        disposed = true;
        framework.Update -= Update;
        Release();
    }
}
