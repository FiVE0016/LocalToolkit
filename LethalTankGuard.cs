using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace LocalToolkit;

internal sealed unsafe class LethalTankGuard(ToolboxPreferences preferences, IClientState client, ICondition condition,
    IObjectTable objects, IFramework framework, IPluginLog log, Func<bool> paused)
{
    private readonly TankBusterHint forecast = new();
    private volatile TankHitHistory? history;
    private (uint Player, uint Job, uint Territory) combat;
    private long nextCheck, retry, nextWarning, lastForecast, busterAt;
    private uint pending;
    private long sent;
    private bool hintFailed;
    internal bool Enabled => preferences.Current.LethalInvulnerability;
    internal bool ReceiverReady { get; set; }
    internal bool WatchBoss => Enabled && preferences.Current.UnknownTankbusterFallback;
    internal TankHitHistory? History => history;
    internal string Status { get; private set; } = "等待进入坦克战斗。";
    internal string? LastDecision { get; private set; }

    // The BossMod forecast supplies timing and targets, not a damage amount.
    internal void ReadBoss(object manager, BossRotationTargetAdapter.Bindings binding)
    {
        if (!WatchBoss || history is not { } current || !framework.IsInFrameworkUpdateThread) return;
        var now = Environment.TickCount64;
        if (hintFailed && now < nextWarning) return;
        try
        {
            busterAt = forecast.Read(manager, binding, current.Player, now);
            lastForecast = now;
            hintFailed = false;
        }
        catch (Exception error)
        {
            busterAt = 0;
            hintFailed = true;
            Warn(now, error);
        }
    }

    private void Warn(long now, Exception error)
    {
        if (now < nextWarning) return;
        nextWarning = now + 15000;
        log.Warning("[致死保护] 本次判断已跳过。{Error}", DiagnosticPrivacy.Error(error));
    }

    internal void Reset()
    {
        history = null;
        combat = default;
        pending = 0;
        retry = sent = busterAt = lastForecast = 0;
        Status = "等待进入坦克战斗。";
    }

    internal void Update(bool available)
    {
        var now = Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 60;
        try
        {
            if (!available || !Enabled || !client.IsLoggedIn || client.IsPvP || !condition[ConditionFlag.InCombat] ||
                condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
                condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78] ||
                condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.Mounted] ||
                objects.LocalPlayer is not { IsDead: false, Address: not 0, CurrentHp: > 0, MaxHp: > 0, EntityId: > 0 } player ||
                TankHitHistory.Invulnerability(player.ClassJob.RowId) == 0)
            {
                if (history != null) Reset();
                return;
            }
            var key = (player.EntityId, player.ClassJob.RowId, client.TerritoryType);
            // Temporary MaxHP buffs must not erase the enemy's entire attack history.
            if (combat.Player != player.EntityId || combat.Job != player.ClassJob.RowId || combat.Territory != client.TerritoryType)
            {
                Reset();
                combat = key;
                history = new(player.EntityId);
            }
            if (history is not { } samples) return;
            var protectedNow = player.StatusList.Any(s => TankHitHistory.Protected(s.StatusId));
            if (pending != 0 && (protectedNow || now - sent >= 2500))
            {
                LastDecision = protectedNow ? $"已检测到无敌状态（技能 {pending}）。" : $"技能 {pending} 已受理，未确认无敌状态。";
                log.Information("[致死保护] {Result}", LastDecision);
                pending = 0;
            }
            if (protectedNow) { Status = "已有无敌效果。"; return; }
            if (paused()) { Status = "自动操作已暂停。"; return; }
            Status = !ReceiverReady ? "未接入伤害回执，无法根据实测伤害预判。" :
                WatchBoss && (hintFailed || lastForecast == 0 || now - lastForecast > 1000)
                ? "正在观察来袭攻击，尚无有效 BossMod 预报连接。" : "正在观察本场攻击。";
            if (now < retry || player.IsCasting || condition[ConditionFlag.Casting] ||
                ActionManager.MemberFunctionPointers.UseAction == null ||
                ActionManager.MemberFunctionPointers.GetAdjustedActionId == null ||
                ActionManager.MemberFunctionPointers.GetActionStatus == null) return;
            var am = ActionManager.Instance();
            if (am == null || am->ActionQueued || am->AnimationLock > 0 || am->AreaTargetingActionId != 0) return;
            var action = TankHitHistory.Invulnerability(player.ClassJob.RowId);
            var effective = TankHitHistory.EffectiveHp(player.CurrentHp, player.MaxHp, player.ShieldPercentage);
            var reason = Threat(player, samples, now, effective);
            if (reason == null) return;

            // Preserve the player's queue. Do not change target or cancel an action to force a cooldown.
            var self = player.GameObjectId;
            if (am->GetAdjustedActionId(action) != action || am->GetActionStatus(ActionType.Action, action, self) != 0 ||
                am->ActionQueued || am->AnimationLock > 0 || am->AreaTargetingActionId != 0 || player.IsDead ||
                TankHitHistory.EffectiveHp(player.CurrentHp, player.MaxHp, player.ShieldPercentage) > effective)
            {
                Status = "已预警，无敌暂不可用。";
                retry = now + 150;
                return;
            }
            retry = now + 250;
            if (!am->UseAction(ActionType.Action, action, self))
            {
                LastDecision = "已预警，游戏未受理无敌请求。";
                return;
            }
            pending = action;
            sent = now;
            retry = now + 3500;
            LastDecision = $"已请求技能 {action}，{reason}。";
            log.Information("[致死保护] 技能 {Action} 已受理，当前体力含盾 {Effective}，{Reason}。", action, effective, reason);
        }
        catch (Exception error) { Warn(now, error); }
    }

    private string? Threat(IPlayerCharacter player, TankHitHistory samples, long now, long effective)
    {
        var measured = false;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IBattleNpc { IsDead: false, Address: not 0, CurrentHp: > 0 } mob ||
                (mob.StatusFlags & StatusFlags.Hostile) == 0) continue;
            if (mob.IsCasting)
            {
                if ((uint)mob.CastActionType != (uint)ActionType.Action ||
                    mob.CastTargetObjectId != player.GameObjectId || mob.CastActionId == 0 ||
                    !TankHitHistory.Imminent(mob.TotalCastTime - mob.CurrentCastTime)) continue;
                var amount = samples.Cast(mob.EntityId, mob.CastActionId, now);
                if (amount >= effective) return $"同一敌人的技能 {mob.CastActionId} 上次单击 {amount}";
                measured |= amount > 0;
                continue;
            }
            if (!mob.IsTargetable || mob.TargetObjectId != player.GameObjectId) continue;
            var melee = samples.Swing(mob.EntityId, 7, now);
            var ranged = samples.Swing(mob.EntityId, 8, now);
            if (Math.Max(melee, ranged) < effective) continue;
            var reach = (melee >= effective ? 3f : 25f) + mob.HitboxRadius + player.HitboxRadius;
            if (System.Numerics.Vector3.DistanceSquared(mob.Position, player.Position) <= reach * reach)
                return $"连续普攻上次单击 {Math.Max(melee, ranged)}";
        }
        var threshold = preferences.Current.UnknownTankbusterThreshold;
        return TankHitHistory.FirstBuster(WatchBoss, measured, effective, player.MaxHp, now, lastForecast, busterAt, threshold)
            ? $"BossMod 预报单次死刑，含盾体力不超过 {threshold}%" : null;
    }
}
