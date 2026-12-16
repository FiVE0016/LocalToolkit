using LocalToolkit;

internal static class MountTests
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var zone in new uint[] { 0, PvpTargetPolicy.Den, 431, 432, 1000 })
        foreach (var flag in Enumerable.Range(0, 16))
            check(PvpMountWindow.Enabled((flag & 1) != 0, (flag & 2) != 0, (flag & 4) != 0, zone, (flag & 8) != 0)
                == (zone == 431 && flag == 7), $"Seal Rock only / active match / both switches {zone} {flag}");

        var origin = new System.Numerics.Vector3(100, 30, -100);
        check(PvpMountWindow.InsideRadius(origin, new(100, 30, -100)), "overlapping enemy");
        check(PvpMountWindow.InsideRadius(origin, new(0.01f, 30, -100)), "enemy beyond the 50y combat scan");
        check(PvpMountWindow.InsideRadius(origin, new(200, 30, -100)), "exactly 100y");
        check(PvpMountWindow.InsideRadius(origin, new(40, -55, -180)), "horizontal 60/80 boundary on different floors");
        check(!PvpMountWindow.InsideRadius(origin, new(200.01f, 30, -100)), "just outside the radius");
        check(!PvpMountWindow.InsideRadius(origin, new(180, 30, -180)), "radial rather than square check");
        var threats = new PvpMatchDiagnostics();
        threats.Mount.HoldForEnemy();
        check(threats.HasChecks && threats.Mount.Attempts == 0 && !threats.Mount.Pending &&
            threats.RotationText().Contains("100 米内有敌人，跳过 1 次检查"), "enemy hold is not a mount request");
        check(threats.Mount.CanRequest(100, true, false), "no extra delay once the enemy leaves");
        var diag = new PvpMatchDiagnostics();
        var w = diag.Mount;
        check(w.Summary == "" && !w.ProtectOpening(100), "no spurious protection on entry");
        check(!w.CanRequest(100, false, false) && !w.CanRequest(100, true, true), "stationary and busy");
        check(w.CanRequest(100, true, false), "running");
        var active = new PvpMountWindow();
        active.Attacked(100);
        check(!active.CanRequest(1599, true, false) && active.CanRequest(1600, true, false),
            "brief loss of an attack target does not trigger a remount");
        w.Submitted(100, true);
        check(diag.HasChecks, "rides alone are reportable");
        check(w.Pending && w.Attempts == 1 && w.Unconfirmed == 1 && w.Confirmed == 0, "not confirmed on submission");
        foreach (var t in new long[] { 190, 1100, 1600, 1700 })
        {
            w.Observe(t, false);
            check(!w.CanRequest(t, true, false), "no duplicate requests during mount cast or acknowledgement gap");
        }
        w.Observe(1840, true);
        w.Observe(2200, true);
        check(w.Confirmed == 1 && !w.Pending && !w.CanRequest(2200, true, false), "one confirmation at 1.74 seconds");
        w.Observe(3100, false);
        check(w.ProtectOpening(3100) && w.ProtectOpening(4099) && !w.ProtectOpening(4100),
            "leave the first second after dismount for attacks instead of Sprint");
        check(!w.CanRequest(6099, true, false) && w.CanRequest(6100, true, false), "dismount grace ends at 3s");
        w.Submitted(6100, false);
        check(!w.Pending && w.Rejected == 1 && !w.CanRequest(9099, true, false), "local rejection backoff");
        w.Observe(9100, true);
        w.Observe(9200, false);
        check(w.Confirmed == 1 && !w.CanRequest(12199, true, false), "manual rides only start grace");
        w.Submitted(12200, true);
        w.Observe(14700, false);
        check(!w.Pending && !w.CanRequest(17699, true, false) && w.CanRequest(17700, true, false),
            "missing acknowledgement times out and backs off");
        w.Observe(18000, true);
        check(w.Attempts == 3 && w.Confirmed == 1 && w.Rejected == 1 && w.Unconfirmed == 1 &&
            diag.RotationText().Contains("尝试 3　确认上坐骑 1　本地拒绝 1　未确认 1"), "late rides are not attributed");
        diag.SampleGauge(100, 3000, 3000);
        diag.SampleGauge(200, 3000, 3000, true);
        diag.SampleGauge(500, 3000, 3000, true);
        diag.SampleGauge(1200, 3000, 3000);
        diag.SampleGauge(1500, 0, 3000);
        check(diag.FullMs == 1400 && diag.MountedFullMs == 1000 && diag.GaugeText.Contains("其中骑乘"),
            "mounted time is a subset of full gauge time");
        check(new PvpMatchDiagnostics().Mount.Attempts == 0, "fresh match");
    }
}
