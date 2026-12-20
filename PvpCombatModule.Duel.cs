using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using static LocalToolkit.PvpTargetPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly PvpScene scene = new();
    private bool InDuel => client.TerritoryType == Den && scene.Duel.CanFight;
    private bool InPvpFight => client.TerritoryType == Den ? InDuel :
        client.TerritoryType != 0 && client.IsPvPExcludingDen;

    // Use the game's duel invitation/opponent, never the selected target or
    // the nearest character. Being in the ring alone is not proof of a duel.
    private uint ReadOpponent()
    {
        if (!client.IsLoggedIn || client.TerritoryType != Den ||
            condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
            GameMain.Addresses.Instance.Value == 0) return 0;
        var game = GameMain.Instance();
        return game == null ? 0 : PvpDuel.ValidId(game->PvPDuelManager.EnemyEntityId,
            objects.LocalPlayer?.EntityId ?? 0);
    }

    private bool DuelBlocksPractice => client.TerritoryType == Den &&
        (scene.Duel.BlocksPractice || condition[ConditionFlag.InDuelingArea] || ReadOpponent() != 0);

    private bool CanAttackOpponent(uint opponent)
    {
        if (opponent == 0 || objects.LocalPlayer is not { Address: not 0, IsDead: false, CurrentHp: > 0 } player ||
            player.EntityId == opponent || ActionManager.MemberFunctionPointers.CanUseActionOnTarget == null ||
            objects.SearchById(opponent) is not IPlayerCharacter
                { Address: not 0, IsDead: false, IsTargetable: true, CurrentHp: > 0 } enemy ||
            enemy.EntityId != opponent) return false;
        var basic = BasicAttack(player.ClassJob.RowId);
        return basic != 0 && ActionManager.CanUseActionOnTarget(basic, (GameObject*)enemy.Address);
    }

    private bool IsDuelOpponent(uint id) => client.TerritoryType != Den || scene.Duel.Allows(id);

    private bool EligibleEnemy(uint territory, IBattleChara enemy) =>
        Eligible(territory, enemy is IPlayerCharacter, enemy is IBattleNpc npc ? npc.NameId : 0,
            enemy.EntityId, scene.Duel);

    // Never let a queued plan switch to the previous dummy, an observer, or a
    // different duel between selection and submission. Zero is a self action.
    private bool DuelTargetValid(ulong enemyId)
    {
        if (client.TerritoryType != Den) return true;
        var opponent = ReadOpponent();
        if (!scene.Duel.BlocksPractice)
            return opponent == 0 && !condition[ConditionFlag.InDuelingArea] &&
                (enemyId == 0 || objects.SearchById(enemyId) is IBattleNpc { NameId: Dummy });
        return scene.Duel.AcceptsSubmission(enemyId, opponent) && CanAttackOpponent(opponent);
    }

    private void RefreshScene(long now)
    {
        var zone = client.TerritoryType;
        if (zone == 0 || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]) return;
        var previous = scene.Duel;
        var duel = default(PvpDuel);
        if (zone == Den)
        {
            var opponent = ReadOpponent();
            duel = new(opponent, condition[ConditionFlag.InDuelingArea],
                daily.Ready && !daily.Maintenance && client.IsPvP && CanAttackOpponent(opponent));
        }

        var desired = scene.Observe(zone, client.IsPvPExcludingDen, duel);
        if (previous.Opponent != duel.Opponent)
        {
            // No territory change occurs between practice and successive duels.
            ResetAwareness();
            FinishMatch();
            ResetFight();
        }
        if (duel.CanFight != previous.CanFight) nextTick = now;
        if (desired is not { } enabled) return;
        if (RotationEnabled != enabled) ToggleRotation();
        var reason = zone != Den ? "进入 PvP 对局" : duel.CanFight ? "单挑开始" :
            previous.Opponent != 0 && duel.Opponent == 0 ? "单挑结束" :
            duel.BlocksPractice ? "等待单挑开始" : "进入狼狱停船场";
        state = $"{reason}，自动循环已{(enabled ? "开启" : "关闭")}。";
        log.Information("[PvP] {Reason}，自动循环已{Mode}。", reason, enabled ? "开启" : "关闭");
    }
}
