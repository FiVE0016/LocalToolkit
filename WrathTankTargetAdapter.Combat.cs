using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private const uint OutOfSight = 562;
    private const ulong NoActionTarget = ulong.MaxValue;
    private const ulong GameDefaultActionTarget = 0xE0000000;
    private long nextInvincibleCheck;
    private bool wrathPausedForInvincibility;
    private bool bossPausedForInvincibility;

    private bool MayAssistCombat() => CombatAssistanceEnabled && !disposed && framework.IsInFrameworkUpdateThread &&
        wrath != null && IsPvE() && borrowedTarget?.Invoke() != true && !automationPaused();

    private static string? DpsModeName(Enum? mode) => mode?.GetType().FullName == "WrathCombo.API.Enum.DPSRotationMode"
        ? Enum.GetName(mode.GetType(), mode) : null;

    private static bool IsDpsMode(Enum? mode) => DpsModeName(mode) is "Manual" or "Tank_Target" ||
        (mode != null && IsAutomatic(mode));

    private bool IsWrathManual(Enum? mode) => DpsModeName(mode) switch
    {
        "Manual" => true,
        "Tank_Target" => objects.LocalPlayer is { } player && player.ClassJob.IsValid && player.ClassJob.Value.Role == 1,
        _ => false,
    };

    private ulong WrathLock(Enum? mode)
    {
        var locked = manualLock?.Invoke() ?? 0;
        return locked != 0 || !IsWrathManual(mode) ? locked : targets?.Target?.GameObjectId ?? 0;
    }

    private static IBattleChara? Enemy(IGameObject? target) => target is
        IBattleChara { Address: not 0, IsTargetable: true, IsDead: false, CurrentHp: > 0 } enemy &&
        (enemy.StatusFlags & StatusFlags.Hostile) != 0 ? enemy : null;

    internal bool IsInvincible(IBattleChara enemy)
    {
        try { return SkipFloor(enemy) || wrath?.Invincible(enemy) == true; }
        catch (Exception error) { Warn(error); return false; }
    }

    internal bool IsSightBlocked(IGameObject enemy)
    {
        try { return wrath is { } binding && !binding.HasLineOfSight(enemy); }
        catch (Exception error) { Warn(error); return false; }
    }

    private void NotifyReachable(IBattleChara enemy)
    {
        if (ApproachEnabled)
            preferReachableTarget?.Invoke(enemy.GameObjectId);
    }

    private static bool ShouldPauseWrathCombat()
    {
        var adapter = Volatile.Read(ref active);
        if (adapter == null || adapter.disposed || !adapter.framework.IsInFrameworkUpdateThread)
            return false;

        try
        {
            // An invincible enemy must not suppress friendly actions. Hostile casts
            // still pass through the final invulnerability check.
            if (adapter.preferences.Current.PartySupportPriority && adapter.PartySupport is { } support &&
                support.Active(adapter.targets?.Target?.GameObjectId ?? 0))
            {
                adapter.nextInvincibleCheck = 0;
                adapter.ReportInvinciblePause(ref adapter.wrathPausedForInvincibility, "WrathCombo", null);
                return support.TryBuff();
            }
            if (adapter.TryProvokeFloor()) return true;
            if (!adapter.InvincibleEnabled || adapter.wrath is not { } binding)
                return false;
            if (!adapter.MayAssistCombat())
                return adapter.ReportInvinciblePause(ref adapter.wrathPausedForInvincibility, "WrathCombo", null);

            var mode = binding.ReadDpsMode();
            var locked = adapter.WrathLock(mode);
            if (locked == 0 && !IsDpsMode(mode))
                return adapter.ReportInvinciblePause(ref adapter.wrathPausedForInvincibility, "WrathCombo", null);
            if (locked != 0 || adapter.IsWrathManual(mode))
            {
                adapter.nextInvincibleCheck = 0;
                var pause = Enemy(adapter.objects.SearchById(locked)) is { } enemy && !adapter.SkipFloor(enemy) && binding.Invincible(enemy);
                return adapter.ReportInvinciblePause(ref adapter.wrathPausedForInvincibility, "WrathCombo",
                    pause ? "手动目标无敌" : null);
            }

            var now = Environment.TickCount64;
            if (now < adapter.nextInvincibleCheck)
                return adapter.wrathPausedForInvincibility;
            adapter.nextInvincibleCheck = now + 150;
            var hasAttackable = ReadTankCandidates(binding.Candidates, includeInvulnerable: false,
                includeBlockedSight: adapter.ApproachEnabled).Count != 0;
            var all = !hasAttackable && AllInvincible(
                ReadTankCandidates(binding.Candidates, includeInvulnerable: true, includeBlockedSight: adapter.ApproachEnabled),
                binding.Invincible);
            return adapter.ReportInvinciblePause(ref adapter.wrathPausedForInvincibility, "WrathCombo", all ? "所有候选敌人无敌" : null);
        }
        catch (Exception error) { adapter.Warn(error); return false; }
    }

    internal bool ShouldPauseBossCombat(ulong locked, IEnumerable<ulong> candidates)
    {
        try
        {
            if (!InvincibleEnabled || !MayAssistCombat() || wrath is not { } binding)
                return ReportInvinciblePause(ref bossPausedForInvincibility, "BossMod", null);
            string? reason;
            if (locked != 0)
                reason = Enemy(objects.SearchById(locked)) is { } enemy && !SkipFloor(enemy) && binding.Invincible(enemy) ? "手动目标无敌" : null;
            else
                reason = AllInvincible(candidates.Select(id => Enemy(objects.SearchById(id))).OfType<IBattleChara>().Where(e => !SkipFloor(e)),
                    binding.Invincible) ? "所有候选敌人无敌" : null;
            return ReportInvinciblePause(ref bossPausedForInvincibility, "BossMod", reason);
        }
        catch (Exception error) { Warn(error); return false; }
    }

    private static bool AllInvincible(IEnumerable<IBattleChara> candidates, Func<IBattleChara, bool> invincible)
    {
        var found = false;
        foreach (var enemy in candidates)
        {
            if (!invincible(enemy))
                return false;
            found = true;
        }
        return found;
    }

    private bool ReportInvinciblePause(ref bool previous, string plugin, string? reason)
    {
        var paused = reason != null;
        if (previous != paused)
        {
            log.Information("[无敌目标] {Plugin} {Status}。", plugin,
                paused ? reason + "，自动循环暂停" : "无敌目标暂停已解除");
            previous = paused;
        }
        return paused;
    }

    private static IBattleChara? SelectWrathInitialTarget(Enum mode, uint button, IBattleChara? current)
    {
        if (IsDpsMode(mode) && GetWrathManualSingleTarget() is { } locked)
            return locked;
        var adapter = Volatile.Read(ref active);
        try
        {
            if (adapter != null && IsDpsMode(mode) && adapter.SkipFloor(current))
                current = adapter.wrath?.Candidates().FirstOrDefault(e =>
                    (e.StatusFlags & StatusFlags.InCombat) != 0 && !adapter.SkipFloor(e));
            if (adapter != null && adapter.TryChooseTwoEnemyTarget(mode, button, current, false, out var preferred))
                return preferred;
            if (current != null)
                return current;
            if (adapter?.ApproachEnabled == true && IsDpsMode(mode) && !adapter.IsWrathManual(mode) &&
                adapter.MayAssistCombat() && adapter.WrathLock(mode) == 0 && adapter.wrath is { } binding)
                return adapter.FindBlockedWrathTarget(binding, button);
        }
        catch (Exception error) { adapter?.Warn(error); }
        return current;
    }

    private static bool ShouldYieldWrathAreaWithoutTarget(Enum mode)
    {
        var adapter = Volatile.Read(ref active);
        try
        {
            return adapter?.ApproachEnabled == true && IsDpsMode(mode) && adapter.MayAssistCombat() &&
                !adapter.IsWrathManual(mode) && adapter.WrathLock(mode) == 0;
        }
        catch (Exception error) { adapter?.Warn(error); return false; }
    }

    private static void ObserveWrathSight(Enum mode, uint actionId, IBattleChara? current)
    {
        var adapter = Volatile.Read(ref active);
        try
        {
            // Before ActionReady, only observe an existing fight. Opening attacks use the regular gate.
            if (adapter?.ApproachEnabled == true && adapter.wrath is { } binding && adapter.condition[ConditionFlag.InCombat] &&
                (adapter.WrathLock(mode) != 0 || adapter.IsWrathManual(mode)))
                adapter.TryAssistWrath(binding, mode, actionId, current, false, 0, out _);
        }
        catch (Exception error) { adapter?.Warn(error); }
    }

    private unsafe IBattleChara? FindBlockedWrathTarget(WrathSelection binding, uint button)
    {
        if (!HostileAction(button) || objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
            return null;

        return ReadTankCandidates(binding.Candidates, includeInvulnerable: false, includeBlockedSight: true)
            .Where(enemy => Enemy(enemy) != null && !SkipFloor(enemy) && CanTryApproach(button, player, enemy))
            .MinBy(enemy => binding.Distance(enemy, player));
    }

    private unsafe bool TryAssistWrath(WrathSelection binding, Enum mode, uint actionId, IBattleChara? current,
        bool explicitTarget, int minimumAreaTargets, out IBattleChara? selected)
    {
        selected = current;
        if (!IsDpsMode(mode) || !MayAssistCombat() || !HostileAction(actionId) ||
            objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
            return false;

        var locked = WrathLock(mode);
        var keepTarget = locked != 0 || IsWrathManual(mode) || explicitTarget;
        var enemy = Enemy(locked != 0 ? objects.SearchById(locked) : current);
        if (enemy == null || SkipFloor(enemy))
            return false;

        var invincible = binding.Invincible(enemy);
        var blocked = ApproachEnabled && !invincible && CanTryApproach(actionId, player, enemy);
        if ((!InvincibleEnabled || !invincible) && !blocked)
            return false;

        selected = keepTarget ? null : FindReachable(binding.Candidates(), target => target, player, binding, actionId, minimumAreaTargets);
        if (selected != null)
            NotifyReachable(selected);
        else if (blocked)
            requestApproach?.Invoke(actionId, enemy.GameObjectId);
        return true;
    }

    internal unsafe bool AllowFinalWrathAttack(uint actionId, ulong requested)
    {
        try
        {
            if (!MayAssistCombat() || objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
                return true;
            var target = requested is 0 or GameDefaultActionTarget ? targets?.Target : objects.SearchById(requested);
            if (provoking != 0) return actionId == Provoke && requested == provoking;
            if (SkipFloor(target) && IsEnemyAction(actionId)) return false;
            if (!HostileAction(actionId)) return true;
            if (Enemy(target) is not { } enemy)
                return true;
            if (InvincibleEnabled && IsInvincible(enemy))
                return false;
            if (!ApproachEnabled)
                return true;
            if (CanTryApproach(actionId, player, enemy))
            {
                requestApproach?.Invoke(actionId, enemy.GameObjectId);
                return false;
            }
            if (ActionManager.GetActionInRangeOrLoS(actionId, (GameObject*)player.Address, (GameObject*)enemy.Address) == 0)
                NotifyReachable(enemy);
            return true;
        }
        catch (Exception error) { Warn(error); return true; }
    }

    internal unsafe ulong RouteBossCombat(uint actionId, ulong requested, IEnumerable<ulong> candidates)
    {
        try
        {
            if (disposed || !framework.IsInFrameworkUpdateThread || !IsPvE()) return requested;
            var target = requested is 0 or GameDefaultActionTarget ? targets?.Target : objects.SearchById(requested);
            var floorTarget = SkipFloor(target) && IsEnemyAction(actionId);
            if (FloorEnabled && wrath is { } areaBinding &&
                FloorInvalidatesArea(areaBinding, actionId, null, 1, selfOnly: true)) return NoActionTarget;
            if (!MayAssistCombat() || wrath is not { } binding || !HostileAction(actionId) ||
                objects.LocalPlayer is not { IsDead: false, Address: not 0 } player)
                return floorTarget ? NoActionTarget : requested;
            if (floorTarget)
            {
                var alternative = FindReachable(candidates, id => Enemy(objects.SearchById(id)), player, binding, actionId, 0);
                return alternative?.GameObjectId ?? NoActionTarget;
            }
            if (Enemy(target) is not { } enemy)
                return requested;

            var invincible = binding.Invincible(enemy);
            if (invincible && !InvincibleEnabled)
                return requested;
            var blocked = ApproachEnabled && !invincible && CanTryApproach(actionId, player, enemy);
            if (invincible || blocked)
            {
                var other = FindReachable(candidates, id => Enemy(objects.SearchById(id)), player, binding, actionId, 0);
                if (other != null)
                {
                    NotifyReachable(other);
                    return other.GameObjectId;
                }
                if (blocked)
                    requestApproach?.Invoke(actionId, requested);
                return NoActionTarget;
            }
            return requested;
        }
        catch (Exception error) { Warn(error); return requested; }
    }

    private bool HostileAction(uint actionId) => data.GetExcelSheet<LuminaAction>()?.GetRowOrDefault(actionId) is
        { CanTargetHostile: true, CanTargetSelf: false, TargetArea: false };

    private unsafe bool CanTryApproach(uint actionId, IGameObject player, IGameObject enemy)
    {
        if (!ActionManager.CanUseActionOnTarget(actionId, (GameObject*)enemy.Address))
            return false;
        var status = ActionManager.GetActionInRangeOrLoS(actionId, (GameObject*)player.Address, (GameObject*)enemy.Address);
        return status == OutOfSight || (status is 565 or 566 && IsSightBlocked(enemy));
    }

    private unsafe IBattleChara? FindReachable<T>(IEnumerable<T> candidates, Func<T, IBattleChara?> getEnemy,
        IGameObject player, WrathSelection binding, uint actionId, int minimumAreaTargets)
    {
        var range = ActionManager.GetActionRange(actionId);
        var bestDistance = float.PositiveInfinity;
        IBattleChara? best = null;
        foreach (var item in candidates)
        {
            if (Enemy(getEnemy(item)) is not { } enemy || SkipFloor(enemy) || binding.Invincible(enemy) || !binding.HasLineOfSight(enemy))
                continue;
            var distance = binding.Distance(enemy, player);
            if (distance < bestDistance && CanReach(actionId, range, distance, (GameObject*)player.Address, (GameObject*)enemy.Address) &&
                (minimumAreaTargets == 0 || binding.AreaCount(actionId, enemy, true) >= minimumAreaTargets &&
                    !FloorInvalidatesArea(binding, actionId, enemy, minimumAreaTargets)))
                (best, bestDistance) = (enemy, distance);
        }
        return best;
    }
}
