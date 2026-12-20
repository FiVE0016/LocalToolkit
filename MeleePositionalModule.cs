using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Binding = LocalToolkit.BossRotationTargetAdapter.Bindings;

namespace LocalToolkit;

internal sealed class MeleePositionalModule(
    IDalamudPluginInterface pi, ToolboxPreferences preferences, DailyStartup daily, IFramework framework,
    IClientState client, ICondition condition, IObjectTable objects, ITargetManager targets, IDataManager data,
    IPluginLog log, TargetPriorityModule priority, SheathedAutomationModule automation,
    CombatApproach? approach, WrathTankTargetAdapter? wrath)
{
    private readonly ICallGateSubscriber<uint[]?> hint = pi.GetIpcSubscriber<uint[]?>("WrathCombo.GetUpcomingPositionalHint");
    private readonly ICallGateSubscriber<bool> rotation = pi.GetIpcSubscriber<bool>("WrathCombo.GetAutoRotationState");
    private readonly ICallGateSubscriber<List<string>> modules = pi.GetIpcSubscriber<List<string>>("BossMod.Rotation.GetActiveModules");
    private readonly ConditionalWeakTable<Binding, BossPositionalGoal> goals = new();
    private readonly MeleeSoloTarget solo = new();
    private uint lastTerritory;
    private long manualUntil, retryAt, lastTick, settledAt, lastLog;
    private long reasonSince, nextWaitLog;
    private bool reportedWait, checking;
    private ulong lastTarget;
    private uint lastJob, lastAction;
    private string name = "";
    private string lastReason = "";
    private MeleeHint? lastHint;
    private volatile string status = "等待身位预测。";

    internal ToolboxPreferences Preferences => preferences;
    internal bool Enabled => preferences.Current.MeleePositionals;
    internal void ManualClear(ulong id)
    {
        if (Enabled && preferences.Current.MeleePositionalSolo && condition[ConditionFlag.InCombat]) solo.ManualClear(id);
    }

    internal void ManualSelect(ulong id) => solo.ManualSelect(id);

    internal string Status => !Enabled ? "已关闭。" : !daily.Ready ? daily.Status :
        Environment.TickCount64 - lastTick > 1_000 ? "等待 BossMod 实时战斗接口。" : status;

    internal void Apply(object manager, Binding binding)
    {
        // A provider reload or a failed optional check must never interrupt BossMod's original update.
        try
        {
            if (!daily.Ready || !framework.IsInFrameworkUpdateThread) return;
            var now = lastTick = Environment.TickCount64;
            if (now < retryAt) return;
            checking = false;
            var reason = Evaluate(manager, binding, now, out var prediction);
            if (reason != lastReason)
            {
                reasonSince = now;
                reportedWait = false;
            }
            else if (checking && prediction == null && !reportedWait && now - reasonSince >= 3_000 && now >= nextWaitLog)
            {
                // Only fixed status messages. Never log player names or target IDs.
                reportedWait = true;
                nextWaitLog = now + 20_000;
                log.Information("[近战身位] 已持续等待至少 3 秒。{Reason}", reason);
            }
            if (lastReason == reason && prediction == lastHint) return;
            lastReason = reason;
            lastHint = prediction;
            if (prediction is not { } h) { status = reason; return; }
            if (h.Action != lastAction)
            {
                lastAction = h.Action;
                name = data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(h.Action)?.Name.ToString() ?? $"#{h.Action}";
            }
            var current = h.Angle switch { 1 => "侧面", 2 => "背面", _ => "正面" };
            var required = h.Side == MeleeSide.Rear ? "背面" : "侧面";
            status = $"当前{current}，{name}需要{required}（第 {h.Lead} 个 GCD）。{reason}";
            if (reason == BossPositionalGoal.Submitted && now >= lastLog)
            {
                lastLog = now + 60_000;
                log.Information("[近战身位] 已向 BossMod 提交站位偏好，技能与路线仍由原插件决定。");
            }
        }
        catch (Exception error)
        {
            retryAt = Environment.TickCount64 + 10_000;
            lastReason = "";
            status = "身位接口暂不可用，已停止提交并等待重试。";
            log.Warning("[近战身位] {Reason} {Error}", status, DiagnosticPrivacy.Error(error));
        }
    }

    private string Evaluate(object manager, Binding binding, long now, out MeleeHint? prediction)
    {
        prediction = null;
        if (!client.IsLoggedIn || client.IsPvP || !condition[ConditionFlag.InCombat] || condition[ConditionFlag.BetweenAreas] ||
            condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.WatchingCutscene] ||
            condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.Mounted] ||
            objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
        {
            lastTarget = 0;
            solo.Reset();
            return "等待 PvE 战斗。";
        }
        var config = preferences.Current;
        var job = player.ClassJob.RowId;
        if (lastJob != job || lastTerritory != client.TerritoryType)
        {
            solo.Reset();
            lastJob = job;
            lastTerritory = client.TerritoryType;
            lastTarget = 0;
        }
        if (!MeleeHint.EnabledJob(job, config.MeleePositionalJobs)) return "当前职业未参与身位协调。";
        if (CombatApproach.ManualMovement() || InputManager.IsAutoRunning()) manualUntil = now + 450;
        var paused = now < manualUntil || player.IsCasting || condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61];
        var locked = priority.ManualCombatLock();
        var borrowed = priority.HasBorrowedTarget();
        var current = targets.Target;
        if (current != null && priority.TemporaryAttackTarget(current.GameObjectId)) current = null;
        var unselected = current == null;
        var goal = goals.GetValue(binding, static b => new BossPositionalGoal(b));
        string? waiting = null;
        if (config.MeleePositionalSolo)
        {
            var soft = targets.SoftTarget != null;
            var hold = paused || borrowed || locked != 0 || soft;
            var candidate = unselected && !hold ? goal.SoloCandidate(manager) : 0;
            var includeCleared = config.MeleePositionalIncludeCleared;
            var selected = solo.Poll(current?.GameObjectId ?? 0, candidate, hold, now,
                cancelPressed: unselected && !priority.TracksManualTargets && ManualTargetInput.ClearPressed(),
                includeCleared: includeCleared);
            if (unselected)
            {
                if (selected != 0) current = objects.SearchById(selected);
                waiting = borrowed ? "其他插件正在借用目标。" : locked != 0 ? "正在等待手动锁定释放。" :
                    soft ? "正在使用临时选中目标。" : solo.Excludes(candidate, includeCleared) ?
                    "已手动取消该目标。重新选中或勾选「手动取消的目标也参与身位判断」可恢复跟随。" :
                    selected != 0 ? "等待游戏同步唯一敌人。" : goal.SoloStatus;
            }
        }
        else solo.Reset();
        if (paused) return "手动移动、跳跃或咏唱期间暂停。";
        checking = true;
        if (current is not IBattleChara { IsDead: false, IsTargetable: true, CurrentHp: > 0 } enemy ||
            (enemy.StatusFlags & StatusFlags.Hostile) == 0)
        {
            lastTarget = 0;
            return waiting ?? "等待可攻击的目标。";
        }
        if (unselected && (enemy.StatusFlags & StatusFlags.InCombat) == 0) return "等待唯一敌人进入战斗。";
        var id = enemy.GameObjectId;
        if (lastTarget != id)
        {
            lastTarget = id;
            settledAt = unselected ? now : now + 150;
        }
        if (now < settledAt || borrowed || (locked != 0 && locked != id)) return "等待目标稳定。";
        if (enemy.ObjectKind == ObjectKind.BattleNpc)
        {
            var npc = data.GetExcelSheet<Lumina.Excel.Sheets.BNpcBase>().GetRowOrDefault(enemy.BaseId);
            if (npc == null) return "无法确认目标的身位要求。";
            if (npc.Value.IsOmnidirectional) return "目标为全向判定，无需绕到侧面或背面。";
        }
        foreach (var buff in enemy.StatusList)
            if (buff.StatusId == 3808) return "目标当前无需身位。";
        if (!rotation.HasFunction || !hint.HasFunction) return "WrathCombo 身位接口尚未就绪。";
        if (!rotation.InvokeFunc()) return "等待 WrathCombo 自动循环。";
        var wire = hint.InvokeFunc();
        if (wire == null || wire.Length == 0) return "已确认目标，WrathCombo 暂未给出身位预测。";
        if (wire.Length == 7 && wire[3] != id) return "WrathCombo 预测的是其他目标，等待目标一致。";
        if (!MeleeHint.TryRead(wire, id, out var h)) return "WrathCombo 身位预测已过期或数据不完整。";
        prediction = h;
        if (h.Satisfied) return "已满足身位。";
        if (h.Lead > Math.Clamp(config.MeleePositionalLead, 1, 3)) return "等待调整时机。";
        foreach (var buff in player.StatusList)
            if (buff.StatusId == 1250) return "真北生效中。";
        if (approach?.Busy == true || !automation.CanPosition(config.MeleePositionalsInAutoDuty, out var duty))
            return "让出手动控制、收刀、任务或寻路。";
        if (wrath?.IsInvincible(enemy) == true || wrath?.IsSightBlocked(enemy) == true)
            return "目标无敌或视线受阻。";
        if (!modules.HasFunction || !MeleeHint.CompatibleMovement(modules.InvokeFunc(), duty))
            return "等待 BossMod 自动移动，或已有其他循环和身位方案。";
        return goal.Apply(manager, player.GameObjectId, id, h.Side, MeleeHint.Cushion(config.MeleePositionalBuffer), duty, unselected);
    }
}
