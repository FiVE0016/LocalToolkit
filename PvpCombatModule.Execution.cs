using FFXIVClientStructs.FFXIV.Client.Game;
using Skill = Lumina.Excel.Sheets.Action;
using Full = LocalToolkit.PvpFullRotation;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private bool TryExecute(ActionManager* manager, Field f, ReadOnlySpan<uint> self, Span<uint> actions, int n)
    {
        if (f.Nearest == null || f.Distance > ProbeRange(40) || f.LowHp > 36000 || waitingForTurn) return false;
        var cfg = Preferences.Current;
        var sheet = data.GetExcelSheet<Skill>();
        var zone = client.TerritoryType;
        ulong chosen = 0;
        if (cfg.PvpAutoRole && f.Role is 43251 or 43257) actions[n++] = f.Role;
        Span<uint> effects = stackalloc uint[64];
        // A different, shorter-ranged finisher must not steal a reachable
        // selected target from the following normal attack pass.
        ulong only = 0;
        if (f.SelectedEnemy is { } preferred && sheet.GetRowOrDefault(PvpTargetPolicy.BasicAttack(f.Job)) is { } basic &&
            InBasicReach(f.Player, preferred, basic, Edge(f.Player, preferred)))
        {
            var statuses = effects[..CopyEnemyStatuses(preferred, effects)];
            if (PvpMitigation.DamageTaken(basic.RowId, statuses, self) > 0 &&
                (!cfg.PvpAvoidGuarded || !PvpGuardPolicy.Guarded(statuses))) only = preferred.GameObjectId;
        }
        uint best = 0;
        var score = int.MinValue;
        foreach (var id in actions[..n])
        {
            var estimate = PvpExecution.Estimate(id, self, zone);
            if (estimate == 0 || f.LowHp > estimate * 2 ||
                sheet.GetRowOrDefault(id) is not { } row || !row.CanTargetHostile || row.TargetArea ||
                row.AffectsPosition || Full.Retreat(id) || row.ActionCategory.RowId == 15 ||
                f.Distance > ProbeRange(row.Range) || !CanTry(manager, f, row)) continue;
            var gcd = row.CooldownGroup == 58 || row.AdditionalCooldownGroup == 58;
            var regular = Full.IsBasic(f.Job, id) || id == 29653;
            if (!row.IsRoleAction && (!gcd && !cfg.PvpAutoAbilities ||
                f.Gcd > 0 && !PvpAbilityPolicy.Weave(f.Gcd) && (regular || row.IsPlayerAction))) continue;

            // Probe only. The winning button goes through the normal final
            // checks (including facing, utility, replacement and retry gates).
            var enemy = Choose(f.Player, row, f.Visible, true, probe: true, opening: true,
                skipGuard: !PvpMitigation.BypassesGuard(id), fullAttack: true, only: only);
            if (enemy == null) continue;
            var statuses = effects[..CopyEnemyStatuses(enemy, effects)];
            var hp = PvpTargetPolicy.EffectiveHp(enemy.CurrentHp, enemy.MaxHp, enemy.ShieldPercentage,
                PvpMitigation.DamageTaken(id, statuses, self));
            if ((!cfg.PvpAvoidGuarded && !PvpMitigation.CanFocus(id, statuses)) || !PvpExecution.Lethal(id, hp, self, zone) ||
                !Full.Utility(id, f.Hp, Health(enemy), f.Enemies, Edge(f.Player, enemy), self, statuses) ||
                manager->GetActionStatus(ActionType.Action, id, enemy.GameObjectId) is not (0 or 565)) continue;

            var selected = cfg.PvpPreferSelected && enemy.GameObjectId == f.Visible;
            var allies = FocusVotes(enemy.EntityId, f.Now);
            var value = (selected ? 10000 : 0) + Math.Min(allies, 48) * 100 +
                (row.Cast100ms == 0 ? 20 : 0) + (regular ? 5 : 0) + (row.IsRoleAction ? 0 : 1);
            if (value > score) (score, best, chosen) = (value, id, enemy.GameObjectId);
        }

        return best != 0 && SubmitExecution(manager, f, self, best, chosen);
    }
}
