using System.Globalization;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

// 原 PPMonitor：记录 Gekko/Kasha 身位命中与移动采样到 events.csv
public sealed unsafe class MonitorModule : IDisposable
{
    private const string ReceiveActionEffectSignature =
        "E8 ?? ?? ?? ?? 48 8B 8D ?? ?? ?? ?? 48 33 CC E8 ?? ?? ?? ?? 48 81 C4 00 05 00 00";
    private const byte ActionTypeAction = 1;
    private const byte EffectTypeDamage = 3;

    private static readonly Dictionary<uint, HashSet<byte>> SuccessMarkers = new()
    {
        [7481] = new HashSet<byte> { 23, 31, 33, 61, 70, 72 },
        [7482] = new HashSet<byte> { 23, 31, 33, 61, 70, 72 },
    };

    private readonly IObjectTable objects;
    private readonly ITargetManager targets;
    private readonly IDataManager data;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly Hook<ReceiveActionEffectDelegate>? hook;
    private readonly ICallGateSubscriber<bool> vnavRunning;
    private readonly ICallGateSubscriber<List<Vector3>> vnavWaypoints;
    private readonly ICallGateSubscriber<uint[]?> wrathHint;
    private readonly TargetAliases aliases = new();
    private readonly MonitorLogWriter writer;
    private volatile bool enabled;
    private volatile bool disposed;
    private Task<bool>? pendingClear;
    private long eventsAtClear;
    private long events;
    private string lastEvent = "none";
    private long nextMoveSample;
    internal Action<uint, ulong>? TankDamage { get; init; }
    internal Func<bool>? ObserveTankDamage { get; init; }
    internal PvpCombatModule? PvpObserver { get; init; }
    internal AllianceHealReceipts? AllianceReceipts { get; init; }
    internal PveAttackReceipts? AttackReceipts { get; init; }
    internal LethalTankGuard? Emergency { get; init; }
    internal bool ReceivesActionEffects => hook?.IsEnabled == true;
    internal FloorHits? FloorHits { get; init; }
    private int lastHeals, lastCleanses, lastRaises;
    private long nextExpiry;

    private delegate void ReceiveActionEffectDelegate(
        uint casterEntityId,
        Character* casterPtr,
        Vector3* targetPos,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds);

    public MonitorModule(IDalamudPluginInterface pi, IGameInteropProvider interop,
        IObjectTable objects, ITargetManager targets, IDataManager data,
        IChatGui chat, IPluginLog log, IFramework framework, ICondition condition)
    {
        this.objects = objects;
        this.targets = targets;
        this.data = data;
        this.chat = chat;
        this.log = log;
        this.framework = framework;
        this.condition = condition;

        var filePath = Path.Combine(pi.GetPluginConfigDirectory(), "events.csv");
        vnavRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        vnavWaypoints = pi.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints");
        wrathHint = pi.GetIpcSubscriber<uint[]?>("WrathCombo.GetUpcomingPositionalHint");
        writer = new MonitorLogWriter(filePath, Header, ex =>
        {
            if (!disposed)
                log.Warning("LocalToolkit: 写入 events.csv 失败，{Error}", DiagnosticPrivacy.Error(ex));
        });

        try
        {
            hook = interop.HookFromSignature<ReceiveActionEffectDelegate>(ReceiveActionEffectSignature, OnActionEffect);
            hook.Enable();
            log.Information("LocalToolkit: 动作效果钩子已启用");
        }
        catch (Exception ex)
        {
            hook?.Dispose();
            hook = null;
            log.Warning(ex, "LocalToolkit: 动作效果钩子失败");
        }

        framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        disposed = true;
        enabled = false;
        framework.Update -= OnUpdate;
        hook?.Dispose();
        _ = writer.Complete();
    }

    private static string Header =>
        "time,type,actionId,actionName,zone,angleDeg,dist,marker,success,px,py,pz,tx,ty,tz,casting,pathRunning,waypoints,targetId,hint";

    private static string Now() => DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static string Number(float? value, string format = "F2")
        => value?.ToString(format, CultureInfo.InvariantCulture) ?? "";

    private void OnUpdate(IFramework _)
    {
        if (AllianceReceipts is { } receipts && (receipts.Submitted | receipts.CleanseSubmitted | receipts.RaiseSubmitted) != 0)
        {
            var receiptTime = Environment.TickCount64;
            if (receiptTime >= nextExpiry)
            {
                nextExpiry = receiptTime + 1000;
                receipts.Expire(receiptTime);
            }
            if (lastCleanses != receipts.CleanseConfirmed || lastRaises != receipts.RaiseConfirmed)
            {
                lastCleanses = receipts.CleanseConfirmed;
                lastRaises = receipts.RaiseConfirmed;
                log.Information("[跨小队治疗] 康复回执 {Cleanses}/{CleanseRequests}，复活效果 {Raises}/{RaiseRequests}。",
                    lastCleanses, receipts.CleanseSubmitted, lastRaises, receipts.RaiseSubmitted);
            }
            var count = receipts.Confirmed;
            if (lastHeals != count)
            {
                lastHeals = count;
                log.Information("[跨小队治疗] 收到治疗效果，累计 {Count} 次，已提交 {Requests} 次。", count, receipts.Submitted);
            }
        }
        if (pendingClear is { IsCompleted: true } cleared)
        {
            pendingClear = null;
            if (cleared.GetAwaiter().GetResult())
            {
                if (Interlocked.Add(ref events, -eventsAtClear) == 0)
                    lastEvent = "none";
                chat.Print("LocalToolkit: 文件已清空");
            }
            else
            {
                chat.PrintError("LocalToolkit: 清空文件失败，请查看卫月日志");
            }
        }

        if (!enabled) return;
        var now = Environment.TickCount64;
        if (now < nextMoveSample) return;
        nextMoveSample = now + 500;
        if (!condition[ConditionFlag.InCombat]) return;
        try { SampleMove(); }
        catch (Exception ex) { log.Warning(ex, "LocalToolkit: 移动采样失败"); }
    }

    private void SampleMove()
    {
        var player = objects.LocalPlayer;
        if (player == null) return;
        var playerPosition = player.Position;
        var target = targets.Target as IBattleChara;
        var targetPosition = target?.Position;
        var zone = "none";
        var deg = 0f;
        var dist = 0f;
        if (target != null && targetPosition is { } position)
        {
            (zone, deg) = Classify(playerPosition, position, target.Rotation);
            dist = DistanceXZ(playerPosition, position);
        }

        var running = -1;
        var waypoints = -1;
        try
        {
            if (vnavRunning.HasFunction) running = vnavRunning.InvokeFunc() ? 1 : 0;
            if (vnavWaypoints.HasFunction)
                waypoints = running == 0 ? 0 : vnavWaypoints.InvokeFunc()?.Count ?? 0;
        }
        catch { /* vnavmesh 可能中途卸载 */ }

        var manager = ActionManager.Instance();
        var casting = manager != null && manager->CastActionId != 0 ? 1 : 0;
        writer.TryWrite(string.Join(",", new[]
        {
            Now(), "MOVE", "", "", zone, Number(deg, "F1"), Number(dist), "", "",
            Number(playerPosition.X), Number(playerPosition.Y), Number(playerPosition.Z),
            Number(targetPosition?.X), Number(targetPosition?.Y), Number(targetPosition?.Z),
            casting.ToString(), running.ToString(), waypoints.ToString(), aliases.For(target?.GameObjectId ?? 0), "",
        }));
    }

    private void OnActionEffect(uint casterEntityId, Character* casterPtr, Vector3* targetPos,
        ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds)
    {
        hook!.Original(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);
        // Share the existing receiver. Never retain pointers, query game objects
        // or invoke a skill here. Party and action checks run on the framework.
        if (Emergency?.History is { } tank && header != null && effects != null && targetEntityIds != null &&
            header->ActionType == ActionTypeAction && header->NumTargets is > 0 and <= 32 && casterEntityId != tank.Player)
        {
            for (var i = 0; i < header->NumTargets; ++i)
            {
                if (targetEntityIds[i].ObjectId != tank.Player) continue;
                // Multi-hit actions must not be mistaken for a single lethal hit.
                var largest = 0;
                foreach (var e in effects[i].Effects)
                    largest = Math.Max(largest, PveAttackReceipts.DamageValue(e.Type, e.Param4, e.Value, e.Param3));
                tank.Record(casterEntityId, header->ActionId, header->GlobalSequence, largest, Environment.TickCount64);
                break;
            }
        }
        if (AttackReceipts?.Watch(casterEntityId) is { } attacks && header != null && effects != null &&
            targetEntityIds != null && header->ActionType == ActionTypeAction && header->NumTargets is > 0 and <= 32 &&
            (header->ActionId is 7 or 8 || header->SourceSequence != 0))
        {
            Span<(ulong Id, int Damage)> hits = stackalloc (ulong, int)[header->NumTargets];
            for (var i = 0; i < hits.Length; ++i)
            {
                var damage = 0;
                foreach (var e in effects[i].Effects)
                    damage += PveAttackReceipts.DamageValue(e.Type, e.Param4, e.Value, e.Param3);
                hits[i] = (targetEntityIds[i].Id, damage);
            }
            attacks.Receive(Environment.TickCount64, header->ActionId, header->GlobalSequence,
                header->AnimationTargetId.Id, hits);
        }
        if (AllianceReceipts is { } receipts && receipts.Watching(casterEntityId) &&
            header != null && effects != null && targetEntityIds != null &&
            header->ActionType == ActionTypeAction && header->SourceSequence != 0 &&
            AllianceSupportPolicy.IsSupport(header->ActionId))
        {
            for (var i = 0; i < Math.Min(32, (int)header->NumTargets); ++i)
            {
                foreach (var effect in effects[i].Effects)
                {
                    if ((effect.Param4 & 0x80) != 0 ||
                        !AllianceSupportPolicy.Confirms(header->ActionId, effect.Type, effect.Value)) continue;
                    receipts.Receive(Environment.TickCount64, casterEntityId, header->ActionId,
                        targetEntityIds[i].ObjectId, header->SourceSequence);
                    break;
                }
            }
        }
        if (FloorHits is { Watching: true } floor && header != null && effects != null &&
            targetEntityIds != null && header->ActionType == ActionTypeAction)
        {
            var now = Environment.TickCount64;
            for (var i = 0; i < Math.Min(32, (int)header->NumTargets); ++i)
            {
                foreach (var effect in effects[i].Effects)
                {
                    if (!PveHpFloor.HitEffect(effect.Type, effect.Param4, effect.Value, effect.Param3)) continue;
                    floor.Push(casterEntityId, targetEntityIds[i].Id, header->GlobalSequence, now);
                    break;
                }
            }
        }
        try { PvpObserver?.ObserveResult(casterEntityId, header, effects, targetEntityIds); }
        catch (Exception ex) { log.Debug("[PvP] 无法读取技能回执。{Error}", DiagnosticPrivacy.Error(ex)); }
        if (PvpObserver is { WatchingFocus: true } pvp && header != null && effects != null &&
            targetEntityIds != null && header->ActionType == ActionTypeAction && header->NumTargets == 1)
        {
            try
            {
                foreach (var effect in effects[0].Effects)
                {
                    if (effect.Type is not (3 or 5 or 6) || effect.Value == 0) continue;
                    pvp.QueueFocusHit(casterEntityId, targetEntityIds[0].ObjectId, header->ActionId);
                    break;
                }
            }
            catch (Exception ex) { log.Debug("[PvP] 无法读取本次伤害。{Error}", DiagnosticPrivacy.Error(ex)); }
        }
        if (ObserveTankDamage?.Invoke() == true)
        {
            try { RecordTankDamage(header, effects, targetEntityIds, casterEntityId); }
            catch (Exception ex) { log.Debug(ex, "LocalToolkit: 读取坦克仇恨观察数据失败"); }
        }
        if (enabled)
        {
            try { Record(header, effects, targetEntityIds, casterEntityId); }
            catch (Exception ex) { log.Warning(ex, "LocalToolkit: 记录失败"); }
        }
    }

    private void RecordTankDamage(ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetsHit, uint caster)
    {
        if (header == null || effects == null || targetsHit == null || header->ActionType != ActionTypeAction)
            return;
        for (var index = 0; index < Math.Min((int)header->NumTargets, 32); ++index)
        {
            foreach (var effect in effects[index].Effects)
            {
                if (effect.Type != EffectTypeDamage)
                    continue;
                TankDamage?.Invoke(caster, targetsHit[index].Id);
                break;
            }
        }
    }

    private void Record(ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds, uint casterEntityId)
    {
        if (header == null || effects == null || targetEntityIds == null || header->ActionType != ActionTypeAction)
            return;
        var actionId = header->ActionId;
        if (!SuccessMarkers.TryGetValue(actionId, out var markers))
            return;
        var player = objects.LocalPlayer;
        if (player == null || casterEntityId != player.EntityId)
            return;

        var name = ActionName(actionId).Replace(",", " ");
        var playerPosition = player.Position;
        var time = Now();
        var hint = HintText();
        for (var targetIndex = 0; targetIndex < header->NumTargets; targetIndex++)
        {
            byte? marker = null;
            var success = false;
            foreach (var effect in effects[targetIndex].Effects)
            {
                if (effect.Type != EffectTypeDamage) continue;
                marker = effect.Param2;
                if (markers.Contains(effect.Param2))
                {
                    success = true;
                    break;
                }
            }
            if (!marker.HasValue)
                continue;

            var targetId = targetEntityIds[targetIndex].Id;
            var target = objects.SearchById(targetId) as IBattleChara;
            var targetPosition = target?.Position;
            var (zone, degrees) = target != null && targetPosition is { } position
                ? Classify(playerPosition, position, target.Rotation)
                : ("unknown", 0f);
            float? angle = target != null ? degrees : null;
            float? distance = targetPosition is { } p ? DistanceXZ(playerPosition, p) : null;
            var queued = writer.TryWrite(string.Join(",", new[]
            {
                time, "POS", actionId.ToString(), name, zone, Number(angle, "F1"), Number(distance),
                marker.Value.ToString(), success ? "1" : "0",
                Number(playerPosition.X), Number(playerPosition.Y), Number(playerPosition.Z),
                Number(targetPosition?.X), Number(targetPosition?.Y), Number(targetPosition?.Z),
                "", "", "", aliases.For(targetId), hint,
            }));
            if (queued)
            {
                lastEvent = $"{actionId} {name} {zone} {Number(angle, "F1")}deg success={success} marker={marker}";
                Interlocked.Increment(ref events);
            }
        }
    }

    private string HintText()
    {
        try
        {
            if (!wrathHint.HasFunction) return "unavailable";
            var v = wrathHint.InvokeFunc();
            return v == null ? "null" : string.Join("|", v);
        }
        catch (Exception ex) { return "error:" + ex.GetType().Name; }
    }

    private string ActionName(uint actionId)
    {
        try
        {
            var row = data.GetExcelSheet<LuminaAction>()?.GetRowOrDefault(actionId);
            return row?.Name.ToString() ?? "#" + actionId;
        }
        catch { return "#" + actionId; }
    }

    private static (string Zone, float Degrees) Classify(Vector3 playerPos, Vector3 targetPos, float targetRotation)
    {
        var dx = playerPos.X - targetPos.X;
        var dz = playerPos.Z - targetPos.Z;
        var length = MathF.Sqrt(dx * dx + dz * dz);
        if (length <= 0.0001f) return ("unknown", 0f);
        dx /= length;
        dz /= length;
        var faceX = MathF.Sin(targetRotation);
        var faceZ = MathF.Cos(targetRotation);
        var dot = Math.Clamp(faceX * dx + faceZ * dz, -1f, 1f);
        var angle = MathF.Acos(dot);
        var deg = angle * 180f / MathF.PI;
        var zone = angle < MathF.PI / 4f ? "front" : angle > MathF.PI * 3f / 4f ? "rear" : "flank";
        return (zone, deg);
    }

    private static float DistanceXZ(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    public void OnCommand(string _, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "on":
                enabled = true;
                chat.Print("LocalToolkit: 记录已开启");
                break;
            case "off":
                enabled = false;
                chat.Print("LocalToolkit: 记录已暂停");
                break;
            case "clear":
                if (pendingClear != null)
                {
                    chat.Print("LocalToolkit: 正在清空文件");
                    break;
                }
                eventsAtClear = Interlocked.Read(ref events);
                pendingClear = writer.RequestClear();
                if (pendingClear == null)
                    chat.PrintError("LocalToolkit: 日志队列繁忙，请稍后重试");
                break;
            default:
                chat.Print($"LocalToolkit: enabled={enabled}, hook={hook != null}, events={Interlocked.Read(ref events)}, dropped={writer.DroppedRows}, last={lastEvent}, file=LocalToolkit/events.csv");
                break;
        }
    }
}
