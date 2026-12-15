using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using static LocalToolkit.PvpAbilityPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly PvpRestWindow restWindow = new();

    private bool SkipElixir(ElixirCheck reason, bool reset = true)
    {
        if (reset) restWindow.Reset();
        if (statsOwner != 0) diagnostics.Observe(Preferences.Current.PvpAutoElixir
            ? reason : ElixirCheck.Disabled, restWindow.ElapsedMs);
        return false;
    }

    private bool TryElixir(ActionManager* manager, IPlayerCharacter player, long now)
    {
        if (!Preferences.Current.PvpAutoElixir || client.TerritoryType == PvpTargetPolicy.Den)
            return SkipElixir(ElixirCheck.Disabled);
        if (!PvpRestWindow.NeedsRecovery(player.CurrentHp, player.MaxHp, player.CurrentMp, player.MaxMp))
            return SkipElixir(ElixirCheck.Full);
        if (now < nextSupplement.GetValueOrDefault(Elixir) ||
            ActionManager.MemberFunctionPointers.ClassifyTarget == null)
            return SkipElixir(ElixirCheck.NotReady);
        var map = AgentMap.Instance();
        if (map == null) return SkipElixir(ElixirCheck.NotReady);
        if (map->IsPlayerMoving || condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61])
            return SkipElixir(ElixirCheck.Moving);
        var position = player.Position;
        if (ThreatNearby(player, position) is { } threat) return SkipElixir(threat);
        if (!restWindow.Ready(now, position, false, false)) return SkipElixir(ElixirCheck.Waiting, false);
        // Do not turn or move the player, nor attempt to force a cast to finish.
        if (map->IsPlayerMoving) return SkipElixir(ElixirCheck.Moving);
        var before = submitted;
        if (!TrySupplement(manager, player, Elixir, now)) return SkipElixir(ElixirCheck.NotReady, false);
        if (statsOwner != 0) diagnostics.Observe(submitted != before ? ElixirCheck.Submitted : ElixirCheck.NotReady,
            restWindow.ElapsedMs);
        restWindow.Reset();
        return true;
    }

    private ElixirCheck? ThreatNearby(IPlayerCharacter player, Vector3 origin)
    {
        // Include hostile NPCs and players regardless of line of sight, facing,
        // Guard, invulnerability or whether they are presently targetable.
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IBattleChara { IsDead: false, CurrentHp: > 0, Address: not 0 } actor ||
                actor.EntityId == player.EntityId) continue;
            var p = actor.Position - origin;
            var radius = PvpRestWindow.Radius + player.HitboxRadius + actor.HitboxRadius;
            if (p.X * p.X + p.Z * p.Z > radius * radius) continue;
            if (actor is IBattleNpc npc && PvpRestWindow.Harmless(client.TerritoryType, npc.BaseId, npc.NameId))
                continue;
            if (ActionManager.ClassifyTarget((Character*)actor.Address) == ActionManager.TargetCategory.Enemy)
                return actor is IPlayerCharacter ? ElixirCheck.Player : ElixirCheck.Npc;
        }
        return null;
    }
}
