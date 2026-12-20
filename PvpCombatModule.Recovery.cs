using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Skill = Lumina.Excel.Sheets.Action;
using Smn = LocalToolkit.PvpSummonerPolicy;
using static LocalToolkit.PvpTargetPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private uint selectionFailure, blockedAction, blockedCode, rejectedAction;
    private long nextFace, nextBlockLog, nextFaceLog, lastCast, retryRejected;
    private bool waitingForTurn, blockedMoving;
    private string blockedReason = "";

    private bool IsPveAction(uint id) => id is > 0 and < SingleTarget &&
        data.GetExcelSheet<Skill>().GetRowOrDefault(id) is { IsPvP: false };

    // Validate an actual job button twice, when planning and before casting.
    // Never trust a numeric icon, a virtual command, or an unvalidated native
    // replacement. Wrath's original delegate retains native transformations.
    private uint AdjustJobAction(ActionManager* manager, uint job, uint button)
    {
        var result = manager->GetAdjustedActionId(button);
        if (!IsPveAction(result)) return result;
        ++diagnostics.PveAdjustments;
        var sheet = data.GetExcelSheet<Skill>();
        if (sheet.GetRowOrDefault(button) is not { IsPvP: true, IsRoleAction: false } source ||
            source.ClassJob.RowId != job) return 0;
        var native = wrathMode.Native(pi, button);
        if (native is 0 or >= SingleTarget || sheet.GetRowOrDefault(native) is not { IsPvP: true, IsRoleAction: false } row ||
            row.ClassJob.RowId != job) return 0;
        ++diagnostics.PveRecovered;
        return native;
    }

    private bool RecoverPvpAttack(ActionManager* manager, IPlayerCharacter player, ulong preferred, bool automatic,
        ulong enemyId, out Plan plan)
    {
        plan = default;
        var job = player.ClassJob.RowId;
        var step = job == PvpWarriorPolicy.Job ? WarriorAttack(manager, player) :
            PvpFullRotation.Step(job, manager->Combo.Action, manager->Combo.Timer);
        if (step == 0) step = BasicAttack(job);
        if (step == 0) return false;
        var id = AdjustJobAction(manager, job, step);
        if (data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not { IsPvP: true, IsRoleAction: false,
                AffectsPosition: false, ActionCategory.RowId: 2 or 3 } row || !IsHostile(row, job, automatic) ||
            Choose(player, row, preferred, automatic, only: enemyId) == null ||
            manager->GetActionStatus(ActionType.Action, id, enemyId) != 0) return false;
        ++diagnostics.PveRecovered;
        plan = new(id, enemyId, enemyId);
        return true;
    }

    private bool TryFace(ActionManager* manager, IBattleChara enemy, Skill skill, bool automatic)
    {
        var now = Environment.TickCount64;
        if (now < nextFace || manager->ActionQueued || manager->AnimationLock > 0 ||
            manager->AreaTargetingActionId != 0 || ActionManager.MemberFunctionPointers.AutoFaceTargetPosition == null ||
            hasSoftTarget() || !AllSkills && !WrathReady(now) || !InPvpSight(enemy)) return false;
        // The client honours its own AutoFaceTargetOnAction option. Never toggle
        // that option or write a character's position, heading or visible target.
        var status = manager->GetActionStatus(ActionType.Action, skill.RowId, enemy.GameObjectId);
        if (status is not (0 or 565)) return false;
        var point = enemy.Position;
        nextFace = now + 900;
        manager->AutoFaceTargetPosition(&point);
        waitingForTurn = automatic;
        if (now >= nextFaceLog)
        {
            nextFaceLog = now + 10000;
            log.Information("[PvP] 技能 {Action} 范围检查返回 565，已请求原生转向并重新检查。", skill.RowId);
        }
        return true;
    }

    private bool Blocked(uint id, uint code, string reason, bool moving = false)
    {
        blockedMoving = moving;
        blockedAction = id;
        blockedCode = code;
        blockedReason = reason;
        return false;
    }

    private void DescribeBlock(long now)
    {
        var detail = blockedCode switch
        {
            562 => "视线受阻", 563 => "无法指定目标", 564 => "目标已死亡",
            565 => "不在技能有效范围", 566 => "超出射程", 568 => "魔力不足",
            572 => "未满足发动条件", 576 => "移动中无法咏唱", 580 => "正在咏唱",
            581 => "受到状态限制", 582 => "技能暂不可用", _ => blockedReason,
        };
        state = $"技能 {blockedAction} 暂停，{detail}。";
        if (blockedMoving) return;
        if (now < nextBlockLog || (lastCast != 0 && now - lastCast < 3500)) return;
        nextBlockLog = now + 10000;
        log.Information("[PvP] 等待技能 {Action}，{Detail}，阶段 {Stage}，返回值 {Code}。",
            blockedAction, detail, blockedReason, blockedCode);
    }

    private bool TryBasic(ActionManager* manager, IPlayerCharacter player, ulong preferred, out Plan plan)
    {
        plan = default;
        var job = player.ClassJob.RowId;
        var basic = BasicAttack(job);
        if (basic == 0 || waitingForTurn || blockedAction == 0 || GcdRemaining(manager) > 0) return false;
        var sheet = data.GetExcelSheet<Skill>();
        if (job == PvpPaladinPolicy.Job) return false; // PlanPaladin already checked the live combo and ranged actions.
        if (job == 20)
        {
            if (sheet.GetRowOrDefault(basic) is not { } first ||
                Choose(player, first, preferred, false, probe: true) is not { } enemy) return false;
            basic = NormalAttack(manager, job, enemy.GameObjectId);
        }
        else if (job == 21) basic = WarriorAttack(manager, player);
        else basic = manager->GetAdjustedActionId(basic);
        if (job == PvpSummonerPolicy.Job && !PvpSummonerPolicy.Basic(basic)) return false;
        if (!PvpAbilityPolicy.MaySubstitute(blockedAction, basic, blockedCode) ||
            sheet.GetRowOrDefault(basic) is not { } row || !IsHostile(row, job, true) ||
            row.ActionCategory.RowId is not (2 or 3) ||
            Choose(player, row, preferred, true) is not { } selected) return false;
        plan = new(basic, selected.GameObjectId, selected.GameObjectId);
        return true;
    }

    private bool ReadyToSubmit(ActionManager* manager, Plan plan)
    {
        if (warriorTiming.HoldGcd(Environment.TickCount64, plan.Action))
            return Blocked(plan.Action, 0, "战士战技回执延迟，等待公共冷却");
        var adjusted = CurrentJob == PvpAstrologianPolicy.Job &&
            (plan.ExactHeal || PvpAstrologianPolicy.Card(plan.Action) || plan.Action is 29246 or 29248 or 29253 or 29254 or 41506 or 41508)
            ? AstButton(manager, PvpFullRotation.Parent(plan.Action))
            : AdjustJobAction(manager, CurrentJob, plan.Action);
        if (adjusted != plan.Action)
            return Blocked(plan.Action, 0, "技能已变换");
        // Automatic plans and their fallback share this gate. A moving
        // Slipstream can still fall back to instant Fountain of Fire.
        if (Smn.HasCast(plan.Action) && ActionManager.MemberFunctionPointers.GetAdjustedCastTime != null &&
            Smn.HoldCast(plan.Action, summonerStand.ElapsedMs,
                ActionManager.GetAdjustedCastTime(ActionType.Action, plan.Action, applyProcs: true)))
            return Blocked(plan.Action, 0, "移动中等待瞬发或站定", moving: true);
        if (!plan.SupportOnly && !GuardAllowsAction(plan.Action, plan.Enemy))
            return Blocked(plan.Action, 0, "目标防御、无敌或暂无可用的交防窗口，重新选敌");
        var status = manager->GetActionStatus(ActionType.Action, plan.Action, plan.Target);
        return status == 0 || Blocked(plan.Action, status, "最终技能检查");
    }
}
