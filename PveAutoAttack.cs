using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

// No independent auto-attack recipient exists. Borrow an empty hard target and
// leave the manual lock, soft target, focus and rotation settings alone.
internal sealed unsafe class PveAutoAttack(ToolboxPreferences preferences, IFramework framework, IClientState client,
    ICondition condition, IObjectTable objects, ITargetManager targets, IDataManager data, IPluginLog log,
    Action<IGameObject?> write, Func<bool> paused)
{
    private readonly PveAttackPolicy plan = new();
    internal PveAttackReceipts Receipts { get; } = new();
    internal WrathTankTargetAdapter? Combat { private get; set; }
    private (uint Player, uint Territory, uint Job) scope;
    private long nextCheck, nextWarning, nextSoftStop;
    private volatile string status = "等待 PvE 战斗。";
    internal bool Enabled => preferences.Current.PveAutoAttack;
    internal string Status => $"{status}\n本次记录的本人普攻（含手动） · {Receipts.Hits} 次，伤害 {Receipts.Damage:N0}";
    internal static bool NativeReady => ActionManager.MemberFunctionPointers.GetActionInRangeOrLoS != null &&
        ActionManager.MemberFunctionPointers.CanUseActionOnTarget != null &&
        (AutoAttackState.MemberFunctionPointers.Set != null || ActionManager.MemberFunctionPointers.UseAction != null);
    internal bool Owns(ulong id) => id != 0 && plan.Temporary == id;

    internal void Manual(ulong id)
    {
        if (!Enabled && scope == default) return;
        plan.Manual(id, Environment.TickCount64);
        Receipts.ClearTarget();
        nextCheck = 0;
    }

    // A successful Wrath request may precede its damage receipt by a cast. This
    // hint never counts as a hit and cannot introduce an unengaged enemy.
    internal void Requested(uint action, ulong target)
    {
        if (!Enabled || !framework.IsInFrameworkUpdateThread || scope == default ||
            action is 0 or 7 or 8 or 7533 || !condition[ConditionFlag.InCombat] || client.IsPvP ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(action) is not { IsPvP: false, CanTargetHostile: true })
            return;
        if (target is 0 or 0xE0000000) target = targets.Target?.GameObjectId ?? 0;
        if (objects.SearchById(target) is IBattleNpc npc && (npc.StatusFlags & StatusFlags.Hostile) != 0)
            plan.NoteRotation(target, Environment.TickCount64);
    }

    internal void Update(bool ready, ulong locked, bool borrowed, bool canTrackInput)
    {
        if (!Enabled && scope == default) return;
        var now = Environment.TickCount64;
        try
        {
            if (!Enabled || !ready || objects.LocalPlayer is not
                { Address: not 0, IsDead: false, CurrentHp: > 0, ClassJob.IsValid: true } player ||
                player.ClassJob.Value.Role == 0)
            {
                Stop();
                return;
            }
            var currentScope = (player.EntityId, client.TerritoryType, player.ClassJob.RowId);
            if (scope != currentScope)
            {
                Stop();
                scope = currentScope;
                Receipts.SetPlayer(player.EntityId);
            }
            var current = targets.Target?.GameObjectId ?? 0;
            if (current == 0 && plan.Temporary != 0 && objects.SearchById(plan.Temporary) is not
                IBattleNpc { IsDead: false, CurrentHp: > 0, IsTargetable: true })
                plan.Release(); // Death/despawn is not a manual cancellation.
            plan.Observe(current, now);
            if (!condition[ConditionFlag.InCombat] || borrowed || condition[ConditionFlag.Mounted] ||
                condition[ConditionFlag.RidingPillion] || condition[ConditionFlag.OccupiedInEvent] ||
                condition[ConditionFlag.OccupiedInQuestEvent] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78])
            {
                if (plan.Temporary != 0 || plan.Started != 0) Release();
                plan.Reset();
                Receipts.ClearTarget();
                status = "等待可操作的 PvE 战斗。";
                return;
            }
            if (now < nextCheck) return;
            nextCheck = now + 120;
            status = Evaluate(player, current, locked, canTrackInput, now);
        }
        catch (Exception ex)
        {
            nextCheck = now + 2000;
            status = "普攻接口暂不可用，稍后重试。";
            Warn(ex);
            try { Release(); } catch (Exception error) { Warn(error); }
        }
    }

    private string Evaluate(IPlayerCharacter player, ulong current, ulong locked, bool canTrackInput, long now)
    {
        if (paused())
        {
            Release();
            return "收刀暂停。";
        }
        if (plan.Waiting(now)) return "刚取消目标，等待 2 秒。";
        if (locked != 0 && current != locked) return "等待手动目标稳定。";
        if (targets.SoftTarget is { } soft)
        {
            // A controller can highlight a party member without changing the hard
            // target. Don't clear either one, or interrupt a player-started attack.
            if (current != 0 && current == plan.Started && now >= nextSoftStop &&
                (soft is not IBattleNpc npc || (npc.StatusFlags & StatusFlags.Hostile) == 0))
            {
                var state = UIState.Instance();
                if (state != null && state->WeaponState.AutoAttackState.IsAutoAttacking)
                {
                    nextSoftStop = now + 1200;
                    SetAttack(state, false);
                }
            }
            return "正在使用临时目标，暂停选敌。";
        }
        var manual = current != 0 && !Owns(current);
        if (manual && (targets.Target is not IBattleNpc selected || (selected.StatusFlags & StatusFlags.Hostile) == 0))
            return "保留队友或互动对象，暂停普攻。";
        if (!manual && !canTrackInput)
            return "手动选敌识别暂不可用，不自动切换目标。";
        var ui = UIState.Instance();
        var manager = ActionManager.Instance();
        if (ui == null || manager == null || !NativeReady)
            return "等待游戏普攻接口。";

        var preferred = plan.Rotation(now);
        var hit = Receipts.RecentTarget(now);
        var active = Valid(current, player, ui, hit, out _);
        var choice = 0UL;
        var nearest = 0UL;
        if (!manual && locked == 0)
        {
            if (preferred == 0 || !(preferred == current ? active : Valid(preferred, player, ui, hit, out _)))
                preferred = 0;
            if (preferred == 0 && hit != 0 && (hit == current ? active : Valid(hit, player, ui, hit, out _)))
                choice = hit;
            if (!active && preferred == 0 && choice == 0)
                nearest = Nearest(player, ui);
        }
        var id = plan.Choose(current, locked, preferred, choice, nearest, active, now);
        if (id == 0)
        {
            Release();
            return manual ? "保留手动选择，等待目标可普攻。" : "射程内没有可普攻的已交战敌人。";
        }
        if (player.IsCasting || condition[ConditionFlag.Casting] || condition[ConditionFlag.Casting87] ||
            manager->ActionQueued || manager->AreaTargetingActionId != 0)
            return "咏唱、技能排队或选择落点中，暂不操作。";

        if (id != current)
        {
            if (manual || locked != 0 || (targets.Target?.GameObjectId ?? 0) != current ||
                targets.SoftTarget != null || objects.SearchById(id) is not IBattleNpc enemy)
                return "保留当前选择。";
            write(enemy);
            if (targets.Target?.GameObjectId != id) return "游戏未接受临时选敌。";
            plan.Claim(id, now);
        }
        if (targets.Target?.GameObjectId != id || targets.SoftTarget != null) return "保留当前选择。";
        ref var attack = ref ui->WeaponState.AutoAttackState;
        if (attack.IsAutoAttacking)
            return manual ? "已开启普攻，跟随手动目标。" :
                id == preferred || id == choice ? "已开启普攻，跟随攻击技能目标。" : "已开启普攻，暂选已交战敌人。";
        if (!plan.TryStart(id, false, now)) return "等待游戏确认普攻状态。";
        // Use the guarded native setter, never simulate a damage action or toggle
        // repeatedly while the client waits for its actor-control update.
        if (!SetAttack(ui, true)) return "游戏暂未允许开启普攻。";
        plan.Accepted(id);
        return "已请求开启普攻，等待游戏确认。";
    }

    private bool Valid(ulong id, IPlayerCharacter player, UIState* ui, ulong hit, out float distance)
    {
        distance = float.PositiveInfinity;
        if (id is 0 or 0xE0000000 or ulong.MaxValue || objects.SearchById(id) is not IBattleNpc
            { Address: not 0, IsDead: false, IsTargetable: true, CurrentHp: > 0 } enemy ||
            (enemy.StatusFlags & (StatusFlags.Hostile | StatusFlags.InCombat)) !=
                (StatusFlags.Hostile | StatusFlags.InCombat)) return false;
        var job = player.ClassJob.RowId;
        distance = PveAttackPolicy.Distance(player.Position, player.HitboxRadius, enemy.Position, enemy.HitboxRadius);
        if (!float.IsFinite(distance) || distance > PveAttackPolicy.Range(job)) return false;
        if (id != hit && enemy.TargetObjectId != player.GameObjectId &&
            WrathTankTargetAdapter.ReadLocalEnmity(enemy.EntityId, ui) < 0) return false;
        if (Combat?.IsInvincible(enemy) == true || Combat?.IsSightBlocked(enemy) == true) return false;
        foreach (var effect in enemy.StatusList)
            if (effect.StatusId is 3 or 926 or 3466) return false;
        var action = PveAttackPolicy.PhysicalRanged(job) ? 8u : 7u;
        return ActionManager.CanUseActionOnTarget(action, (GameObject*)enemy.Address) &&
            ActionManager.GetActionInRangeOrLoS(action, (GameObject*)player.Address, (GameObject*)enemy.Address) == 0;
    }

    private ulong Nearest(IPlayerCharacter player, UIState* ui)
    {
        // Use the local enmity list, never all hostile monsters in the world.
        var entries = ui->Hater.Haters;
        var count = ui->Hater.HaterCount;
        if (count < 1 || count > entries.Length) return 0;
        var best = 0UL;
        var closest = float.PositiveInfinity;
        foreach (ref readonly var entry in entries[..count])
        {
            if (!Valid(entry.EntityId, player, ui, 0, out var distance) || distance >= closest) continue;
            closest = distance;
            best = entry.EntityId;
        }
        return best;
    }

    private static bool SetAttack(UIState* ui, bool enabled)
    {
        ref var attack = ref ui->WeaponState.AutoAttackState;
        if (attack.IsAutoAttacking == enabled) return true;
        if (AutoAttackState.MemberFunctionPointers.Set != null) return attack.Set(enabled);
        // Older builds may expose only the same general action the player can use.
        var manager = ActionManager.Instance();
        return manager != null && !manager->ActionQueued && manager->AreaTargetingActionId == 0 &&
            ActionManager.MemberFunctionPointers.UseAction != null &&
            manager->UseAction(ActionType.GeneralAction, 1, 0xE0000000);
    }

    private void Release()
    {
        var current = targets.Target?.GameObjectId ?? 0;
        if (current != 0 && (current == plan.Started || Owns(current)))
        {
            var ui = UIState.Instance();
            if (ui != null && ui->WeaponState.AutoAttackState.IsAutoAttacking)
                SetAttack(ui, false);
            if (Owns(current) && targets.Target?.GameObjectId == current) write(null);
        }
        plan.Release();
    }

    internal void Stop()
    {
        try
        {
            if ((plan.Temporary != 0 || plan.Started != 0) && framework.IsInFrameworkUpdateThread &&
                client.IsLoggedIn && !client.IsPvP && !condition[ConditionFlag.BetweenAreas] &&
                !condition[ConditionFlag.BetweenAreas51] && scope.Territory == client.TerritoryType &&
                objects.LocalPlayer?.EntityId == scope.Player) Release();
        }
        catch (Exception error) { Warn(error); }
        finally
        {
            Receipts.SetPlayer(0);
            plan.Reset();
            scope = default;
            nextCheck = nextSoftStop = 0;
            status = "等待 PvE 战斗。";
        }
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning) return;
        nextWarning = now + 10_000;
        log.Warning("[PvE 自动普攻] 暂停本次操作。{Error}", DiagnosticPrivacy.Error(error));
    }
}
