using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Manual = LocalToolkit.PvpManualGuardPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    // Run after TryRoute, so a legal substitute is still allowed. A null mode
    // means UseActionLocation: both action and victim must come from that call.
    internal bool AllowManualAttack(ActionManager* manager, uint button, ulong requested,
        ActionManager.UseActionMode? mode, out ulong observed)
    {
        observed = 0;
        if (disposed || submitting || routing || manager == null || !framework.IsInFrameworkUpdateThread)
            return true;
        try
        {
            var cfg = Preferences.Current;
            var protect = cfg.PvpManualGuard;
            var track = !mode.HasValue && statsOwner != 0 && statsZone == client.TerritoryType;
            var checkPlayers = (protect || track) && InPvpFight;
            var excludeDummies = Manual.ExcludeDummies(DuelBlocksPractice, cfg.PvpTargeting, RotationEnabled);
            if ((!checkPlayers && !excludeDummies) ||
                !InPvp() || completed || !daily.Ready || daily.Maintenance ||
                objects.LocalPlayer is not { Address: not 0, IsDead: false } player) return true;

            var queued = mode == ActionManager.UseActionMode.Queue && manager->ActionQueued &&
                manager->QueuedActionType == ActionType.Action && manager->QueuedActionId == button
                    ? manager->QueuedTargetId.Id : 0UL;
            var useVisible = mode is ActionManager.UseActionMode.None or ActionManager.UseActionMode.Combo &&
                requested is 0 or 0xE0000000;
            var victim = Manual.Target(requested, queued, useVisible ? visibleTarget() : 0, useVisible,
                mode.HasValue && hasSoftTarget());
            if (victim == 0 || victim == player.GameObjectId ||
                objects.SearchById(victim) is not IBattleChara { Address: not 0 } enemy) return true;
            // A pre-duel queue can still point at the dummy. Resolve the
            // actual attack below, even if the dummy is now untargetable.
            var dummy = excludeDummies && enemy is IBattleNpc { NameId: PvpTargetPolicy.Dummy };
            var job = player.ClassJob.RowId;
            if (!dummy)
            {
                if (!checkPlayers || enemy is not IPlayerCharacter { IsTargetable: true, IsDead: false, CurrentHp: > 0 } ||
                    !IsDuelOpponent(enemy.EntityId)) return true;
                var basic = PvpTargetPolicy.BasicAttack(job);
                if (basic == 0 || ActionManager.MemberFunctionPointers.CanUseActionOnTarget == null ||
                    !ActionManager.CanUseActionOnTarget(basic, (GameObject*)enemy.Address)) return true;
            }

            var sheet = data.GetExcelSheet<Skill>();
            var id = button;
            if (mode.HasValue && mode != ActionManager.UseActionMode.Queue)
            {
                // Avoid querying Wrath for friendly spells. Some heal presets
                // record a preferred ally even when the button is merely read.
                if (button != PvpTargetPolicy.SingleTarget && button != PvpAbilityPolicy.RoleSlot &&
                    !PvpFullRotation.Placeholder(button) &&
                    sheet.GetRowOrDefault(button) is not { IsPvP: true, CanTargetHostile: true }) return true;
                if (ActionManager.MemberFunctionPointers.GetAdjustedActionId == null) return true;
                id = manager->GetAdjustedActionId(button);
                // A plugin can change selection during adjustment. Never veto
                // a stale target; the final location callback will recheck.
                if (hasSoftTarget() || useVisible && visibleTarget() != victim) return true;
            }
            if (id is 0 or >= PvpTargetPolicy.SingleTarget || sheet.GetRowOrDefault(id) is not { } row ||
                !Manual.Directed(id, row.IsPvP, row.CanTargetHostile, row.TargetArea, row.ActionCategory.RowId, row.Range,
                    row.CanTargetAlly || row.CanTargetParty || row.CanTargetAlliance || row.CanTargetSelf ||
                    row.CanTargetOwnPet || row.CanTargetPartyPet, !mode.HasValue) ||
                (row.IsRoleAction ? !MatchesRole(row.ClassJobCategory.Value, job) : row.ClassJob.RowId != job))
                return true;
            if (dummy)
            {
                state = "单挑期间已拦下对木人的攻击。";
                return false;
            }
            if (protect && !GuardAllowsAction(id, enemy.GameObjectId, manual: true))
            {
                state = "手动按键保护已拦下攻击，目标正在防御或不满足大招条件。";
                return false;
            }
            if (track) observed = enemy.GameObjectId;
            return true;
        }
        catch (Exception error)
        {
            log.Debug("[PvP] 手动攻击检查暂不可用。{Error}", DiagnosticPrivacy.Error(error));
            return true;
        }
    }
}
