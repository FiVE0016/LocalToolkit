using System.Numerics;
using LocalToolkit;
using static LocalToolkit.CliffGuardPolicy;

internal static class GroundTests
{
    internal static void Run(Action<bool, string> check)
    {
        const float frame = 1f / 60;
        const GroundSample floor = GroundSample.Underfoot, empty = GroundSample.Empty;
        foreach (var type in new uint[] { 4, 5, 28, 37, 39 })
        {
            check(CliffGround.Eligible(858, 858, type), $"PvE type {type}");
            check(!CliffGround.Eligible(858, 845, type), "wrong reverse mapping");
            foreach (var zone in new uint[] { 0, 556, 679, 730, 1372 })
                check(!CliffGround.Eligible(zone, zone, type), "special decks retain their own checks");
        }
        foreach (var type in new uint[] { 0, 2, 6, 7, 9 })
            check(!CliffGround.Eligible(123, 123, type), "non-trial / PvP excluded");
        check(CliffGround.Classify(.02f) == floor && CliffGround.Classify(-.25f) == floor, "grounded height tolerance");
        check(CliffGround.Classify(-1) == GroundSample.Surface, "don't treat stairs or a drop as empty");
        check(CliffGround.Classify(float.NaN) == GroundSample.Unknown, "unknown height");

        GroundSample Platform(Vector3 p) => p.X < 0 ? floor : empty;
        var edge = new Vector2(-.12f, 0);
        bool Walk(Vector2 at, Vector2 dir, Func<Vector3, GroundSample> sample) =>
            WouldLeave(default, at, dir, frame, 0, sample);
        check(Walk(edge, Vector2.UnitX, Platform), "unregistered platform");
        check(Walk(new(-.005f, 0), new(.10f, .995f), Platform), "grazing approach has one supported flank");
        check(!Walk(edge, -Vector2.UnitX, Platform) && !Walk(edge, Vector2.UnitY, Platform), "return and parallel");
        check(!Walk(edge, Vector2.Zero, Platform), "idle");
        check(!Walk(edge, Vector2.UnitX, _ => empty), "no ground reading under player");
        check(!Walk(edge, Vector2.UnitX, p => p.X < 0 ? GroundSample.Surface : empty), "airborne");
        check(!Walk(edge, Vector2.UnitX, p => p.X < 0 ? floor : GroundSample.Surface), "lower step");
        check(!Walk(edge, Vector2.UnitX, p => p.Z > .05f ? GroundSample.Unknown : Platform(p)), "partial probe failure");
        check(!Walk(edge, Vector2.UnitX, p => MathF.Abs(p.X - .23f) < .02f ? empty : floor), "transverse seam");
        check(!Walk(edge, Vector2.UnitX, p => p.X > 0 && MathF.Abs(p.Z) < .02f ? empty : floor), "longitudinal seam");
        check(!Walk(edge, new(float.NaN, 0), _ => throw new Exception()), "invalid input cannot reach native probe");
        var known = new CliffArena(0, 0, 20, false);
        check(WouldLeave(known, edge, Vector2.UnitX, frame, 0, Platform), "interior gap on known map");
        check(!WouldLeave(known, edge, Vector2.UnitX, frame), "disabled probes retain static boundary only");
        check(WouldLeave(known, new(19.9f, 0), Vector2.UnitX, frame, 0, _ => GroundSample.Unknown), "known edge with unavailable probe");
        check(!WouldLeave(default, edge, Vector2.UnitX, frame), "probe disabled and no geometry");
        check(WouldDashOut(default, 24401, edge, MathF.PI / 2, null, null, null, y: 0, sample: Platform), "forward dash off platform");
        check(WouldDashOut(default, 94, edge, 0, null, null, null, DashDirection.CameraForward, -MathF.PI / 2, 0, Platform), "camera jump over edge");
        check(!WouldDashOut(default, 94, edge, 0, null, null, null, DashDirection.CameraForward, MathF.PI / 2, 0, Platform), "camera turns back");
        check(WouldDashOut(default, 2262, edge, 0, null, new(4, 0), null, sample: Platform), "ground skill in void");
        check(WouldDashOut(default, 7386, edge, 0, new(5, 0), null, null, sample: Platform), "target contact in void");
        check(!WouldDashOut(default, 7386, edge, 0, new(5, 0), null, null,
            sample: p => p.X > 4 || p.X < 0 ? floor : empty), "cross a gap to a supported target");
        check(!WouldDashOut(default, 1, edge, 0, null, null, null, sample: _ => throw new Exception()), "ordinary skill");

        // Synthetic diagonal approach at a 14 ms interval. Keep real character traces out of the test data.
        var trace = Enumerable.Range(0, 9).Select(i => new Vector2(106 - .063f * i, 119.5f + .072f * i)).ToArray();
        foreach (uint zone in new uint[] { 845, 858 })
        {
            check(ShinryuFloor.Resolve(zone, new(97,0,119), 0) == new CliffArena(100,100,20,false), "Titania arena");
            var arena = CliffArena.For(zone)!.Value;
            check(!UnsafeLanding(arena, new(100,100), new(117,117)), "square corner safe");
            check(UnsafeLanding(arena, new(100,100), new(121,100)), "east edge");
            var first = -1;
            for (var i = 0; i + 1 < trace.Length; i++)
            {
                var dir = trace[i + 1] - trace[i];
                var stop = WouldLeave(arena, trace[i], dir, .014f);
                if (stop && first < 0) first = i;
                check(!WouldLeave(arena, trace[i], -dir, .014f), "retreat at south edge");
                check(!WouldLeave(arena, trace[i], -Vector2.UnitX, .014f), "slide along south edge");
                check(stop == WouldLeave(default, trace[i], dir, .014f, 0, p => p.Z < 120 ? floor : empty),
                    "probe-only and fixed boundary agree on the diagonal route");
                check(stop == WouldLeave(arena, trace[i], WorldDirection(0, 1, -.72f), .014f), "facing and trace agree");
            }
            check(first == 4 && trace[first].Y < 120 && trace[^1].Y > 120, "intercept before crossing");
        }
    }
}
