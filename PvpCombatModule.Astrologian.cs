using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Ast = LocalToolkit.PvpAstrologianPolicy;
using Full = LocalToolkit.PvpFullRotation;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly HashSet<uint> astrologianSubmitted = [];

    private uint AstButton(ActionManager* manager, uint button)
    {
        // In Wrath, even querying 29243 can register a competing heal target.
        // The base heal never transforms. Only Double Cast becomes 29247.
        if (button == Ast.Benefic) return Ast.Benefic;
        var native = wrathMode.Native(pi, button);
        return native != 0 ? native : manager->GetAdjustedActionId(button);
    }

    private static bool KeepAstCharge(ActionManager* manager, uint action, bool needsHealing)
    {
        if (action != Ast.DoubleMalefic || ActionManager.MemberFunctionPointers.GetCurrentCharges == null ||
            ActionManager.MemberFunctionPointers.GetRecastGroupDetail == null) return false;
        var gravity = manager->GetRecastGroupDetail(0); // CN Gravity II group 1
        var remaining = gravity != null && gravity->IsActive ? Math.Max(0, gravity->Total - gravity->Elapsed) : 0;
        return Ast.KeepCharge(action, manager->GetCurrentCharges(Ast.DoubleCast), remaining, needsHealing);
    }

    // The Wolves' Den and the Wrath-only mode reach PlanCombo, not FullRotation.
    // A recommended draw or card must not fall into the manual-only branch.
    private bool PlanAstCard(ActionManager* manager, IPlayerCharacter player, ulong preferred,
        uint recommendation, Skill basic, out Plan plan)
    {
        plan = default;
        Span<uint> buffer = stackalloc uint[64], route = stackalloc uint[5];
        var self = buffer[..CopyStatuses(player, buffer)];
        var count = Ast.CardRoute(route, recommendation, AstButton(manager, Ast.DoubleCast),
            Preferences.Current.PvpAutoAbilities);
        var spells = data.GetExcelSheet<Skill>();
        var now = Environment.TickCount64;
        var gcd = GcdRemaining(manager);
        foreach (var id in route[..count])
        {
            if (id == rejectedAction && now < retryRejected ||
                spells.GetRowOrDefault(id) is not { IsPvP: true, ClassJob.RowId: Ast.Job,
                    IsRoleAction: false, TargetArea: false, AffectsPosition: false } row ||
                (row.CooldownGroup == 58 || row.AdditionalCooldownGroup == 58) && gcd > 0 ||
                KeepAstCharge(manager, id, false)) continue;
            var replacement = AstButton(manager, Full.Parent(id));
            if (Ast.Card(id) ? !Ast.CardReady(id, replacement, self) : replacement != id) continue;
            if (row.CanTargetSelf && !row.CanTargetHostile)
            {
                if (manager->GetActionStatus(ActionType.Action, id, player.GameObjectId) != 0) continue;
                var damage = id is Ast.Lord or Ast.Macrocosmos;
                var contact = Choose(player, basic, preferred, false, damage ? row.EffectRange : 0,
                    probe: true, selfAction: id);
                if (contact == null || !InPvpSight(contact) || damage && Vector3.Distance(player.Position, contact.Position) >
                    row.EffectRange + contact.HitboxRadius) continue;
                plan = new(id, player.GameObjectId, contact.GameObjectId, SupportOnly: !damage);
                return true;
            }
            if (!IsHostile(row, Ast.Job, true) ||
                Choose(player, row, preferred, true, probe: true, opening: true) is not { } enemy ||
                manager->GetActionStatus(ActionType.Action, id, enemy.GameObjectId) is not (0 or 565)) continue;
            if (Choose(player, row, preferred, true, only: enemy.GameObjectId) != null)
            {
                plan = new(id, enemy.GameObjectId, enemy.GameObjectId);
                return true;
            }
            if (waitingForTurn) return false;
        }
        state = "占星术士等待卡牌、可用攻击或公共冷却。";
        return false;
    }

    private Ast.Group AstGroup(IPlayerCharacter player, int enemies20)
    {
        var group = new Ast.Group { Enemies20 = enemies20 };
        for (var i = -1; i < Math.Min(8, party.Length); ++i)
        {
            if (PartyMember(player, i) is not { } ally) continue;
            var hp = Health(ally);
            var distance = Vector3.Distance(player.Position, ally.Position);
            float macro = 0;
            if (hp <= 70 && distance <= 20)
                foreach (var status in ally.StatusList)
                    if (status.StatusId == 3104 && status.SourceId == player.EntityId)
                    {
                        macro = status.RemainingTime;
                        break;
                    }
            group.Observe(hp, distance, macro);
        }
        return group;
    }

    // Use the same resolved-target entry point as a placed action. Wrath's
    // UseAction retargeter may otherwise replace an explicit ally with its own
    // heal stack. Do not touch its presets, manual casts or visible target.
    // Null means the recipient changed before any request was made.
    private bool? SendAstHeal(ActionManager* manager, Plan plan)
    {
        if (plan.Action is not (Ast.Benefic or Ast.DoubleBenefic) || !AllSkills ||
            ActionManager.MemberFunctionPointers.UseActionLocation == null ||
            objects.LocalPlayer is not { ClassJob.RowId: Ast.Job, Address: not 0 } player) return null;
        for (var i = -1; i < Math.Min(8, party.Length); ++i)
        {
            if (PartyMember(player, i) is not { } ally || ally.GameObjectId != plan.Target) continue;
            if (ally.CurrentHp == 0 || ally.CurrentHp >= ally.MaxHp || Edge(player, ally) > RotationRange(30) ||
                i >= 0 && (!ActionManager.CanUseActionOnTarget(plan.Action, (GameObject*)ally.Address) ||
                    ActionManager.GetActionInRangeOrLoS(plan.Action, (GameObject*)player.Address, (GameObject*)ally.Address) != 0))
                return null;
            var position = ally.Position;
            return manager->UseActionLocation(ActionType.Action, plan.Action, ally.GameObjectId, &position, 0, 0);
        }
        return null;
    }
}
