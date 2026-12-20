using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Pld = LocalToolkit.PvpPaladinPolicy;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private int paladinLimits;
    private long lastConfiteorRequest, lastConfiteorConfirmed;

    private bool TryPhalanx(ActionManager* manager, IPlayerCharacter player, long now, ReadOnlySpan<uint> self)
    {
        if (!Preferences.Current.PvpPaladinLimit || !InPvpFight ||
            now < nextSupplement.GetValueOrDefault(Pld.Phalanx) ||
            LimitBreakController.Addresses.Instance.Value == 0) return false;
        var gauge = LimitBreakController.Instance();
        if (gauge == null || gauge->BarUnits == 0 || gauge->CurrentUnits != gauge->BarUnits ||
            !AllSkills && resolver?.PaladinEnabled() != true || manager->GetAdjustedActionId(Pld.Phalanx) != Pld.Phalanx)
            return false;
        var injured = 0;
        Span<uint> statuses = stackalloc uint[64];
        var duel = InDuel;
        var allies = duel ? 0 : Math.Min(8, party.Length);
        for (var i = 0; i < allies && injured < 2; i++)
        {
            if (party[i] is not { EntityId: > 0 and not 0xE0000000 } member || member.EntityId == player.EntityId ||
                objects.SearchById(member.EntityId) is not IPlayerCharacter { IsDead: false, IsTargetable: true } ally)
                continue;
            if (Pld.ProtectAlly(ally.CurrentHp, ally.MaxHp, Vector3.DistanceSquared(player.Position, ally.Position),
                    statuses[..CopyStatuses(ally, statuses)])) ++injured;
        }
        if (!Pld.UsePhalanx(player.CurrentHp, player.MaxHp, injured, gauge->CurrentUnits, gauge->BarUnits, self,
                !duel && Preferences.Current.PvpSmartLimit && Awareness.Active && Awareness.Attackers >= 2 && Awareness.ShouldGuard) ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(Pld.Phalanx) is not { IsPvP: true, ClassJob.RowId: Pld.Job,
                ActionCategory.RowId: 15, CanTargetSelf: true, AffectsPosition: false, TargetArea: false, EffectRange: 15 } ||
            manager->GetActionStatus(ActionType.Action, Pld.Phalanx, player.GameObjectId) != 0) return false;
        if (!RotationEnabled || now < holdUntil || manager->ActionQueued || manager->AreaTargetingActionId != 0 ||
            hasSoftTarget() || manager->AnimationLock > 0 || !DuelTargetValid(0)) return true;
        submitting = true;
        try
        {
            nextTick = now + 200;
            nextSupplement[Pld.Phalanx] = now + 3000;
            var before = manager->LastUsedActionSequence;
            if (!RecordAttempt(manager, Pld.Phalanx, now, before,
                    manager->UseAction(ActionType.Action, Pld.Phalanx, player.GameObjectId)))
            {
                state = "列阵提交未被接受，继续检查常规生存技能。";
                return true;
            }
            ++submitted;
            ++supplements;
            ++paladinLimits;
            lastCast = now;
            state = "已自动提交列阵。";
            log.Information("[PvP] 已自动提交列阵，自身血量 {Hp}%，附近至少 {Count} 名低血量队友。",
                player.CurrentHp * 100UL / Math.Max(1u, player.MaxHp), injured);
            return true;
        }
        finally { submitting = false; }
    }

    // Wrath checks Intervene before all attacks. Preserve the player's manual
    // dash and use only enabled alternatives, validated on real candidates.
    private bool PlanPaladin(ActionManager* manager, IPlayerCharacter player, ulong preferred,
        ulong original, uint recommended, out Plan plan)
    {
        plan = default;
        if (resolver == null || !resolver.PaladinEnabled() || !Pld.Recommendation(recommended)) return false;
        var now = Environment.TickCount64;
        var gcd = GcdRemaining(manager);
        var recovering = Pld.Recovering(lastConfiteorRequest, lastConfiteorConfirmed, now);
        var combat = condition[ConditionFlag.InCombat];
        var options = resolver.PaladinOptions();
        Span<uint> buffer = stackalloc uint[64], order = stackalloc uint[6];
        var self = buffer[..CopyStatuses(player, buffer)];
        var step = Pld.Step(manager->Combo.Action, manager->Combo.Timer, self);
        var count = Pld.Order(order, options, manager->GetAdjustedActionId(Pld.Phalanx),
            manager->GetAdjustedActionId(Pld.Imperator), step, combat, gcd,
            Pld.HealWithHoly(player.CurrentHp, player.MaxHp, resolver.HolyThreshold), recovering);
        var sheet = data.GetExcelSheet<Skill>();
        foreach (var id in order[..count])
        {
            if ((id == rejectedAction && now < retryRejected) || manager->GetAdjustedActionId(id) != id ||
                sheet.GetRowOrDefault(id) is not { } row || !IsHostile(row, Pld.Job, true)) continue;
            var first = Choose(player, row, preferred, false, probe: true);
            if (first == null) continue;
            // A directly hittable Guard can otherwise hide an exposed target
            // requiring a turn. Retain the original if no alternative passes.
            var keep = Preferences.Current.PvpPreferSelected && first.GameObjectId == preferred;
            var alternate = Pld.PreferExposed(id, keep, buffer[..CopyEnemyStatuses(first, buffer)])
                ? Choose(player, row, preferred, false, probe: true, skipGuard: true) : null;
            for (var pass = alternate == null ? 1 : 0; pass < 2; ++pass)
            {
                var probe = pass == 0 ? alternate! : first;
                if (manager->GetActionStatus(ActionType.Action, id, probe.GameObjectId) is not (0 or 565)) continue;
                if (probe.GameObjectId != original)
                {
                    if (!Pld.Recommendation(resolver.Recommend(probe))) return false;
                    if (statsOwner != 0) ++diagnostics.Reranks;
                }
                // Never request a turn before cooldown and Wrath validation.
                var chosen = Choose(player, row, preferred, true, only: probe.GameObjectId, skipGuard: pass == 0);
                if (chosen != null)
                {
                    plan = new(id, chosen.GameObjectId, chosen.GameObjectId);
                    return true;
                }
                if (waitingForTurn) break;
            }
            if (waitingForTurn) break;
        }
        if (statsOwner != 0)
            diagnostics.Wait(waitingForTurn ? RotationCheck.Turn : gcd > 0 || recovering ? RotationCheck.Gcd : RotationCheck.Skill);
        state = recovering ? "悔罪回执延迟，骑士等待公共冷却。" :
            gcd > 0 ? "骑士等待公共冷却。" : "骑士等待技能就绪或目标进入有效范围。";
        return false;
    }

    private bool PaladinSheltron(ActionManager* manager, IPlayerCharacter player, ulong visible, long now)
    {
        if (!Preferences.Current.PvpAutoAbilities || !PvpAbilityPolicy.Weave(GcdRemaining(manager)) ||
            player.ShieldPercentage > 0 || resolver?.PaladinEnabled() != true || !resolver.SheltronEnabled() ||
            player.StatusList.Any(s => s.StatusId is Pld.Hallowed or 3026) ||
            manager->GetActionStatus(ActionType.Action, Pld.Sheltron, player.GameObjectId) != 0 ||
            data.GetExcelSheet<Skill>().GetRowOrDefault(Pld.Fast) is not { } basic ||
            Choose(player, basic, visible, false, probe: true) is not { } enemy ||
            !Pld.Recommendation(resolver.Recommend(enemy))) return false;
        return TrySupplement(manager, player, Pld.Sheltron, now);
    }
}
