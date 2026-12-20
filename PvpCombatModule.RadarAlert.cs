using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly PvpRadarAlert radarAlert = new();

    private readonly Dictionary<uint, int> radarBasicRanges = new();

    internal int RadarBasicRange(uint job)
    {
        if (data == null || job == 0) return 0;
        if (radarBasicRanges.TryGetValue(job, out var range)) return range;
        var id = PvpTargetPolicy.BasicAttack(job);
        if (id == 0 || data.GetExcelSheet<Skill>().GetRowOrDefault(id) is not
            { IsPvP: true, CanTargetHostile: true, Range: > 0 } row || row.ClassJob.RowId != job) return 0;
        return radarBasicRanges[job] = row.Range;
    }

    private static bool InRadarReach(IPlayerCharacter player, IPlayerCharacter enemy, Skill skill, int range)
    {
        var distance = Edge(player, enemy);
        if (!enemy.IsTargetable || !(distance <= range)) return false;
        var target = (GameObject*)enemy.Address;
        if (!ActionManager.CanUseActionOnTarget(skill.RowId, target)) return false;
        // A custom alert can reach beyond the native range check. Keep line of sight.
        if (distance > skill.Range) return GroundLineClear(player.Position, enemy.Position);
        var result = ActionManager.GetActionInRangeOrLoS(skill.RowId, (GameObject*)player.Address, target);
        // Facing away need not silence the radar, but a wall must.
        return result == 0 || result == 565 && GroundLineClear(player.Position, enemy.Position);
    }

    internal bool TryRadarSound(int soundId)
    {
        try
        {
            if (soundId is < 1 or > Configuration.RadarSoundCount ||
                disposed || framework == null || framework.IsFrameworkUnloading || client?.IsLoggedIn != true ||
                UIGlobals.MemberFunctionPointers.PlaySoundEffect == null) return false;
            UIGlobals.PlayChatSoundEffect((uint)soundId);
            return true;
        }
        catch (Exception) { return false; }
    }
}
