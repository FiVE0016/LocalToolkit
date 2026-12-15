using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Binding = LocalToolkit.BossRotationTargetAdapter.Bindings;

namespace LocalToolkit;

internal sealed class AoePositionModule(
    IDalamudPluginInterface pi, ToolboxPreferences preferences, DailyStartup daily, IFramework framework,
    IClientState client, ICondition condition, IObjectTable objects, ITargetManager targets, IDataManager data,
    IPluginLog log, TargetPriorityModule priority, SheathedAutomationModule automation,
    CombatApproach? approach, WrathTankTargetAdapter wrath)
{
    private readonly ICallGateSubscriber<bool> rotation = pi.GetIpcSubscriber<bool>("WrathCombo.GetAutoRotationState");
    private readonly ICallGateSubscriber<List<string>> modules = pi.GetIpcSubscriber<List<string>>("BossMod.Rotation.GetActiveModules");
    private readonly ConditionalWeakTable<Binding, BossPositionalGoal> goals = new();
    private readonly HashSet<ulong> candidates = [];
    private long manualUntil, lastTick, nextCandidates, retryAt, nextLog;
    private uint lastSkill;
    private byte lastLevel;
    private int lastMinimum;
    private AreaShape? shape;
    private string description = "";
    private volatile string status = "等待群攻判断。";

    internal ToolboxPreferences Preferences => preferences;
    internal bool Enabled => preferences.Current.AutoAoePosition;
    internal string Status => !Enabled ? "群攻自动站位未开启。" : !daily.Ready ? daily.Status :
        Environment.TickCount64 - lastTick > 1000 ? "等待 BossMod 实时战斗接口。" : status;

    internal void Apply(object manager, Binding binding)
    {
        if (!daily.Ready || !framework.IsInFrameworkUpdateThread) return;
        var now = lastTick = Environment.TickCount64;
        if (now < retryAt) return;
        try { status = Evaluate(manager, binding, now); }
        catch (Exception error)
        {
            retryAt = now + 10_000;
            wrath.ClearAreaChoice();
            status = "群攻站位接口暂不可用，已暂停并等待重试。";
            log.Warning("[群攻自动站位] {Reason} {Error}", status, DiagnosticPrivacy.Error(error));
        }
    }

    private string Evaluate(object manager, Binding binding, long now)
    {
        if (!client.IsLoggedIn || client.IsPvP || !condition[ConditionFlag.InCombat] ||
            condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
            condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
            condition[ConditionFlag.Mounted] || objects.LocalPlayer is not
                { IsDead: false, Address: not 0, ClassJob.IsValid: true } player)
        {
            wrath.ClearAreaChoice();
            nextCandidates = 0;
            return "等待 PvE 战斗。";
        }
        if (CombatApproach.ManualMovement() || InputManager.IsAutoRunning()) manualUntil = now + 450;
        if (now < manualUntil || player.IsCasting || condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61])
            return "手动移动、跳跃或咏唱期间暂停。";
        var locked = priority.ManualCombatLock();
        if (priority.HasBorrowedTarget() || targets.SoftTarget != null || locked != 0 && wrath.ManualSingleTargetOnly)
        {
            wrath.ClearAreaChoice();
            return "让出手动单体或临时选中的目标。";
        }

        var sample = wrath.AreaChoice;
        if (!sample.Fresh(now, player.GameObjectId, client.TerritoryType, player.ClassJob.RowId))
            return "等待 WrathCombo 选择群攻技能。";
        if (locked != 0 && locked != sample.Target) return "保留手动锁定的目标。";
        var minimum = sample.Threshold;
        if (lastSkill != sample.Action || lastLevel != player.Level || lastMinimum != minimum)
        {
            var row = data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(sample.Action);
            shape = row is { IsPvP: false } a && a.ClassJobLevel <= player.Level
                ? AreaShape.Read(a.RowId, a.ActionCategory.RowId, a.CastType, a.Range, a.EffectRange,
                    a.XAxisModifier, a.CanTargetSelf, a.CanTargetHostile, a.TargetArea)
                : null;
            description = shape is { } s
                ? $"{row?.Name}（{s.Name}，{s.Radius} 米），至少 {minimum} 个目标。已向 BossMod 提交群攻站位偏好。"
                : "";
            lastSkill = sample.Action;
            lastLevel = player.Level;
            lastMinimum = minimum;
        }
        if (shape is not { } skill) return "当前技能为目标溅射或未适配的范围，无需调整。";
        if (!rotation.HasFunction || !rotation.InvokeFunc())
        {
            wrath.ClearAreaChoice();
            return "等待 WrathCombo 自动循环。";
        }
        if (approach?.Busy == true || !automation.CanPosition(true, out var duty))
            return "让出手动控制、收刀、任务或寻路。";
        if (!modules.HasFunction || !MeleeHint.CompatibleMovement(modules.InvokeFunc(), duty))
            return "等待 BossMod 自动移动，或已有其他循环和站位方案。";

        // Refresh filtered IDs at most ten times per second. BossMod reads fresh positions and
        // hazard zones on every tick, and discards the score on the very next AIHints.Clear.
        if (now >= nextCandidates)
        {
            wrath.ReadAreaCandidates(candidates);
            nextCandidates = now + 100;
        }
        if (candidates.Count < minimum) return "等待足够的群攻目标。";
        var goal = goals.GetValue(binding, static b => new BossPositionalGoal(b));
        var result = goal.ApplyArea(manager, player.GameObjectId, sample.Target, duty, minimum,
            player.ClassJob.Value.Role is 1 or 2 ? 3f : 25f,
            skill.CastType, skill.Radius, skill.HalfWidthOrDegrees, candidates.Contains);
        if (result != BossPositionalGoal.Submitted) return result;
        if (now >= nextLog)
        {
            nextLog = now + 30_000;
            log.Information("[群攻自动站位] 技能 #{Action}，{Shape}，至少 {Minimum} 个目标，已提交给 BossMod 寻路。",
                sample.Action, skill.Name, minimum);
        }
        return description;
    }
}
