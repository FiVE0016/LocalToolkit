using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skill = Lumina.Excel.Sheets.Action;
using Smn = LocalToolkit.PvpSummonerPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    // Wrath 1.0.4.29 checks the dash before both spells. Continue its
    // priority list for an automatic button only, never move the player.
    private uint SummonerRanged(ActionManager* manager, IPlayerCharacter player, ulong preferred, ulong enemy)
    {
        var basic = manager->GetAdjustedActionId(Smn.Ruin);
        if (!Smn.Basic(basic)) return 0;
        if (basic == Smn.RuinIV || GcdRemaining(manager) > 0 || resolver == null) return basic;

        var sheet = data.GetExcelSheet<Skill>();
        var forced = Preferences.Current.PvpPreferSelected && enemy == preferred ? preferred : 0;
        bool Available(uint id)
        {
            if (id == rejectedAction && Environment.TickCount64 < retryRejected ||
                sheet.GetRowOrDefault(id) is not { ActionCategory.RowId: 2, AdditionalCooldownGroup: 58 } row ||
                !IsHostile(row, Smn.Job, true) || manager->GetAdjustedActionId(id) != id ||
                ActionManager.MemberFunctionPointers.GetRecastGroupDetail == null || row.CooldownGroup == 0)
                return false;
            var recast = manager->GetRecastGroupDetail(row.CooldownGroup - 1);
            if (recast == null || recast->IsActive && recast->Elapsed < recast->Total) return false;
            // Probe without a turn. PlanCombo then ranks and rechecks the
            // actual action, including a fresh Wrath call on a target change.
            var target = Choose(player, row, preferred, false, probe: true, only: forced);
            return target != null &&
                manager->GetActionStatus(ActionType.Action, id, target.GameObjectId) is 0 or 565;
        }
        var mountain = resolver.MountainEnabled() && Available(Smn.Mountain);
        return Smn.Next(basic, mountain, !mountain && resolver.SlipstreamEnabled() && Available(Smn.Slipstream));
    }

    // Positions are estimates for splash damage only. The primary target
    // must still pass the native line-of-sight, range and status checks.
    private int SummonerContacts(IPlayerCharacter player, Skill skill, Span<Vector3> contacts, ReadOnlySpan<uint> self)
    {
        var origin = player.Position;
        var reach = skill.Range + skill.EffectRange + 2;
        var count = 0;
        Span<uint> effects = stackalloc uint[64];
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IBattleChara { IsTargetable: true, IsDead: false, CurrentHp: > 0, Address: not 0 } enemy ||
                enemy.GameObjectId is 0 or 0xE0000000 || enemy.GameObjectId == player.GameObjectId ||
                !PvpTargetPolicy.Eligible(client.TerritoryType, enemy is IPlayerCharacter, enemy is IBattleNpc npc ? npc.NameId : 0) ||
                Vector3.DistanceSquared(origin, enemy.Position) > reach * reach ||
                !ActionManager.CanUseActionOnTarget(skill.RowId, (GameObject*)enemy.Address)) continue;
            var statuses = effects[..CopyStatuses(enemy, effects)];
            if (Smn.Protected(statuses) || PvpMitigation.DamageTaken(skill.RowId, statuses, self) <= 0) continue;
            contacts[count++] = enemy.Position;
            if (count == contacts.Length) break;
        }
        return count;
    }
}
