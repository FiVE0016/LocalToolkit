using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using Lumina.Excel.Sheets;

namespace LocalToolkit;

internal sealed unsafe partial class CliffGuardModule
{
    private uint probeZone;
    private bool probeEligible, probeRequested;
    private long retryDutyAt, retryProbeAt;
    private Func<Vector3, GroundSample>? sample, sampler;

    private bool IsProbeDuty(uint zone)
    {
        if (zone == 0) return false;
        if (zone == probeZone) return probeEligible;
        if (Environment.TickCount64 < retryDutyAt) return false;
        try
        {
            var row = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(zone)?.ContentFinderCondition.RowId ?? 0;
            var duty = row == 0 ? null : data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(row);
            probeEligible = duty is { } d && CliffGround.Eligible(zone, d.TerritoryType.RowId, d.ContentType.RowId);
            probeZone = zone;
            return probeEligible;
        }
        catch (Exception ex)
        {
            retryDutyAt = Environment.TickCount64 + 10_000;
            log.Warning("[悬崖保护] 副本类型暂时无法确认，保留已知边界。{Error}", DiagnosticPrivacy.Error(ex));
            return false;
        }
    }

    private static BGCollisionModule* Collision()
    {
        if (BGCollisionModule.MemberFunctionPointers.RaycastMaterialFilter == null) return null;
        var game = Framework.Instance();
        if (game == null) return null;
        var bg = game->BGCollisionModule;
        return bg == null || bg->ShuttingDown || bg->SceneManager == null || bg->LoadInProgressCounter != 0
            ? null : bg;
    }

    // Called on the game thread, never from the hotbar status detour. Missing scene data
    // is unknown, not empty. Match character collision (0x2000), not line of sight.
    private GroundSample ReadGround(Vector3 point)
    {
        try
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z) ||
                Environment.TickCount64 < retryProbeAt) return GroundSample.Unknown;
            var bg = Collision();
            if (bg == null) return GroundSample.Unknown;
            var filter = new RaycastMaterialFilter { Mask = 0x2000, Value = 0x2000 };
            var start = point + 1.5f * Vector3.UnitY;
            var down = -Vector3.UnitY;
            RaycastHit hit = default;
            if (!bg->RaycastMaterialFilter(&hit, &start, &down, 7.5f, 1, (int*)&filter))
                return GroundSample.Empty;
            return CliffGround.Classify(hit.Point.Y - point.Y);
        }
        catch (Exception ex)
        {
            retryProbeAt = Environment.TickCount64 + 10_000;
            log.Warning("[悬崖保护] 地面探测暂停，保留已知边界。{Error}", DiagnosticPrivacy.Error(ex));
            return GroundSample.Unknown;
        }
    }

    private bool PrepareGround(Vector3 position, long now)
    {
        sample = null;
        if (!probeRequested) return true;
        var known = CliffArena.For(territory).HasValue;
        if (now >= retryProbeAt && ReadGround(position) == GroundSample.Underfoot)
        {
            sample = sampler ??= ReadGround;
            FloorStatus = known ? "已登记场地边界，同时探测前方地面。" : "当前副本没有固定边界，正在探测前方地面。";
            return true;
        }
        FloorStatus = known ? "暂时无法确认脚下地面，仍检查已登记的场地边界。" : "正在等待确认脚下地面。";
        if (!known) Status = "地面未确认，暂不拦截。";
        return known;
    }
}
