using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private const uint MountRoulette = 9;
    private const ulong NoMountTarget = 0xE0000000;
    private bool AutoMount => PvpMountWindow.Enabled(RotationEnabled, Preferences.Current.PvpSealRockMount,
        client.IsPvPExcludingDen, client.TerritoryType, completed);

    internal uint RiddenMount => objects.LocalPlayer is { Address: not 0 } player
        ? ((Character*)player.Address)->Mount.MountId : 0u;

    internal string PreferredMountName => Preferences.Current.PvpSealRockMountId is > 0 and var id
        ? data.GetExcelSheet<Lumina.Excel.Sheets.Mount>().GetRowOrDefault(id)?.Singular.ExtractText() ?? "随机坐骑"
        : "随机坐骑";

    private bool Mounting => condition[ConditionFlag.Mounting] || condition[ConditionFlag.Mounting71];

    private bool WaitingForMount(long now)
    {
        if (client.TerritoryType != PvpIconFilter.SealRock || statsOwner == 0) return false;
        var travel = diagnostics.Mount;
        var mounted = condition[ConditionFlag.Mounted] || RiddenMount != 0;
        travel.Observe(now, mounted);
        if (!AutoMount) return false;
        if (mounted || Mounting || travel.Pending)
        {
            ResetMachinist();
            burst.Reset();
            sprintWindow.Reset();
            restWindow.Reset();
            state = mounted ? "骑乘中，下坐骑后自动继续。" : "等待上坐骑。";
            diagnostics.Wait(mounted ? RotationCheck.Mounted : RotationCheck.Casting);
            return true;
        }
        return false;
    }

    // The combat scan only considers attackable targets within 50y. Travel must
    // also account for mounted, untargetable or obscured enemies beyond that scan.
    private bool ClearToMount(IPlayerCharacter player)
    {
        if (ActionManager.MemberFunctionPointers.ClassifyTarget == null) return false;
        var origin = player.Position;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { Address: not 0, IsDead: false, CurrentHp: > 0 } other ||
                other.EntityId is 0 or 0xE0000000 || other.EntityId == player.EntityId ||
                !PvpMountWindow.InsideRadius(origin, other.Position)) continue;
            if (ActionManager.ClassifyTarget((Character*)other.Address) != ActionManager.TargetCategory.Enemy)
                continue;
            diagnostics.Mount.HoldForEnemy();
            return false;
        }
        return true;
    }

    // Reached only after higher-priority actions have had a chance. Seal Rock
    // allows riders to keep moving and to remount while the combat flag lingers.
    private bool TrySealRockMount(ActionManager* manager, IPlayerCharacter player, long now)
    {
        if (!AutoMount || statsOwner == 0) return false;
        var travel = diagnostics.Mount;
        var map = AgentMap.Instance();
        if (map == null || !travel.CanRequest(now, map->IsPlayerMoving, Mounting ||
                condition[ConditionFlag.RidingPillion] || condition[ConditionFlag.Jumping] ||
                condition[ConditionFlag.Jumping61] || condition[ConditionFlag.Occupied] ||
                condition[ConditionFlag.OccupiedInEvent] || condition[ConditionFlag.OccupiedInQuestEvent] ||
                condition[ConditionFlag.Occupied39] || condition[ConditionFlag.LoggingOut]) ||
            player.StatusList.Any(s => s.StatusId is 1778 or 1945 or 3620)) return false;

        var id = Preferences.Current.PvpSealRockMountId;
        var type = ActionType.Mount;
        if (id == 0 || PlayerState.Addresses.Instance.Value == 0 || PlayerState.Instance() == null ||
            PlayerState.MemberFunctionPointers.IsMountUnlocked == null ||
            data.GetExcelSheet<Lumina.Excel.Sheets.Mount>().GetRowOrDefault(id) == null ||
            !PlayerState.Instance()->IsMountUnlocked(id))
        {
            id = MountRoulette;
            type = ActionType.GeneralAction;
        }
        if (manager->GetActionStatus(type, id, NoMountTarget) != 0) return false;
        if (!map->IsPlayerMoving || !InPvp() || RiddenMount != 0 || manager->ActionQueued ||
            player.IsCasting || player.IsDead || manager->AnimationLock > 0 || manager->AreaTargetingActionId != 0 ||
            hasSoftTarget() || now < holdUntil || !ClearToMount(player)) return false;

        submitting = true;
        try
        {
            var accepted = manager->UseAction(type, id, NoMountTarget);
            travel.Submitted(now, accepted);
            statsDirty = true;
            restWindow.Reset();
            sprintWindow.Reset();
            state = accepted ? "已提交骑乘，等待确认。" : "骑乘未受理，稍后重试。";
            return true;
        }
        finally { submitting = false; }
    }
}
