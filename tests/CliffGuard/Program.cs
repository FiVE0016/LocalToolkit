using System.Numerics;
using LocalToolkit;
using static LocalToolkit.CliffGuardPolicy;

var count = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException("FAIL " + name);
    count++;
}
foreach (var enabled in new[] { false, true })
foreach (var manual in new[] { false, true })
foreach (var includeManual in new[] { false, true })
{
    Check(ShouldCheck(enabled, includeManual, manual, false) == (enabled && (!manual || includeManual)), "movement options");
    Check(!ShouldCheck(enabled, includeManual, manual, true), "ignore additive inputs");
}
foreach (var zone in new uint[] { 293, 556, 679, 730, 801, 850 })
foreach (var combat in new[] { false, true })
foreach (var always in new[] { false, true })
{
    var active = AllowsPhase(zone, combat, always);
    Check(active == (combat || always || zone == 556), $"phase gate {zone} {combat} {always}");
    Check(!(active && ShouldCheck(false, true, true, false)), "phase option cannot override disabled protection");
    Check(!(active && ShouldCheck(true, false, true, false)), "phase option cannot enable manual checks");
}
Check(WorldDirection(1, 0, 0) == Vector2.UnitX, "standard left");
Check(Vector2.Distance(WorldDirection(0, 1, MathF.PI), -Vector2.UnitY) < .00001f, "legacy camera zero");
Check(Vector2.Distance(WorldDirection(0, 1, MathF.PI / 2), Vector2.UnitX) < .00001f, "camera turned");
Check(Vector2.Distance(WorldDirection(1, 0, MathF.PI / 2), -Vector2.UnitY) < .00001f, "turned left");
Check(CliffArena.For(0) == null && CliffArena.For(uint.MaxValue) == null && CliffArena.For(129) == null, "unknown territories");
Check(CliffArena.For(992) == new CliffArena(100, 100, 20, false), "Zodiark");
Check(CliffArena.For(1140) == new CliffArena(100, 100, 15, false), "Golbez");
Check(CliffArena.For(1096) == new CliffArena(100, 100, 20, true), "Rubicante");
Check(CliffArena.For(432) == null && CliffArena.For(694) == null, "breakable walls require phase data");
DashDirectionTests.Run(Check);
GroundTests.Run(Check);
Check(CliffDash.CanPredict(94, false) && CliffDash.CanPredict(94, true), "check before queue and again at execution");
Check(!CliffDash.CanPredict(2262, false) && CliffDash.CanPredict(2262, true), "ground reticle needs a final point");
Check(CliffDash.CanPredict(7515, false) && CliffDash.CanPredict(7515, true), "recheck target backsteps");
Check(CliffDash.CanPredict(7386, false) && CliffDash.CanPredict(7386, true), "recheck target dashes");
Check(!CliffDash.CanPredict(1, false) && !CliffDash.CanPredict(1, true), "regular attacks bypass prediction");
var documented = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "arenas.md"))
    .Where(line => line.StartsWith("| ") && char.IsAsciiDigit(line[2]))
    .Select(line => uint.Parse(line.Split('|')[1])).ToList();
var territories = 0;
for (uint zone = 1; zone < 10000; zone++)
{
    if (CliffArena.For(zone) is not { } a) continue;
    Check(documented.Remove(zone), $"territory {zone} must have its own evidence row");
    territories++;
    if (zone == 556)
    {
        OzmaTests.Run(a, Check);
        continue;
    }
    var c = new Vector2(a.X, a.Z);
    var speed = 1f / 60;
    Check(a.Size > 1 && float.IsFinite(a.Size), "real boundary");
    Check(!WouldLeave(a, c, Vector2.One, speed), "center");
    foreach (var dir in new[] { Vector2.UnitX, Vector2.UnitY, -Vector2.UnitX, -Vector2.UnitY })
    {
        var tangent = new Vector2(dir.Y, -dir.X);
        var half = dir.X == 0 ? a.SizeZ : a.Size;
        var edge = c + dir * (half - .1f);
        var outside = c + dir * (half + 1);
        Check(WouldLeave(a, edge, dir, speed), "outward");
        Check(WouldLeave(a, edge, dir * .2f, speed), "analog");
        Check(!WouldLeave(a, edge, -dir, speed), "inward");
        Check(!WouldLeave(a, edge, tangent, speed), "tangent");
        Check(!WouldLeave(a, edge, Vector2.Zero, speed), "idle");
        Check(!WouldLeave(a, outside, -dir, speed), "return to arena");
        Check(!WouldLeave(a, edge, new(float.NaN, 0), speed), "invalid input");
        Check(!WouldLeave(a, edge, dir, float.NaN), "invalid clock");
        Check(!WouldLeave(a, edge - dir, dir, .25f), "bounded lead");
        Check(WouldLeave(a, edge - .45f * dir, dir, .10f), "slow frame");
        Check(UnsafeLanding(a, edge, outside), "dash out");
        Check(!UnsafeLanding(a, edge, c), "dash in");
        Check(!UnsafeLanding(a, outside, c), "escape");
        Check(!UnsafeLanding(a, edge, new(float.NaN, 0)), "unknown location");
        Check(!UnsafeLanding(a, edge, new(1_000_000, 1_000_000)), "placeholder coordinates");
        Check(!UnsafeLanding(a, edge, c + dir * half), "touched edge but did not cross");
        var heading = MathF.Atan2(dir.X, dir.Y);
        var inward = heading + MathF.PI;
        Check(WouldDashOut(a, 24401, edge, heading, null, null, null), "dash facing out");
        Check(!WouldDashOut(a, 24401, edge, inward, null, null, null), "turn inward before dash");
        Check(!WouldDashOut(a, 94, edge, heading, null, null, null), "backstep to safety");
        Check(WouldDashOut(a, 94, edge, inward, null, null, null), "turn before queued backstep");
        Check(WouldDashOut(a, 7515, edge, heading, edge - dir * 3, null, null), "backstep away from enemy");
        Check(!WouldDashOut(a, 7515, edge, heading, null, null, null), "enemy disappeared");
        Check(WouldDashOut(a, 2262, edge, heading, null, outside, null), "ground point outside");
        Check(!WouldDashOut(a, 2262, edge, heading, null, edge - dir * 5, null), "ground point inside");
        Check(!WouldDashOut(a, 2262, edge, heading, null, Vector2.Zero, null), "no resolved ground point");
        Check(WouldDashOut(a, 49078, edge, inward, null, null, dir), "input-directed movement");
        Check(!WouldDashOut(a, 49078, edge, heading, null, null, null), "stale input ignored");
        var start = edge - 5 * dir;
        Check(!WouldDashOut(a, 7386, start, heading, CliffDash.TargetContact(start, outside, .5f, 3), null, null), "large boss contact inside");
        Check(WouldDashOut(a, 7386, start, heading, CliffDash.TargetContact(start, outside, .5f, .25f), null, null), "small target contact outside");
        Check(!WouldDashOut(a, 1, edge, heading, outside, outside, dir), "other skills remain available");
    }
    var diagonal = Vector2.Normalize(Vector2.One);
    var shortSide = MathF.Min(a.Size, a.SizeZ);
    var nearCorner = c + diagonal * (shortSide - .1f);
    Check(WouldLeave(a, nearCorner, diagonal, speed) == a.Circle, "circle vs square step");
    Check(UnsafeLanding(a, c, c + diagonal * (shortSide + 1)) == a.Circle, "circle vs square landing");
    if (!a.Circle)
        Check(WouldLeave(a, c + new Vector2(a.Size - .1f, a.SizeZ - .1f), new(1, -1), speed), "crossing one edge at a corner");
}
Check(territories >= 46 && documented.Count == 0, "no duplicate or missing territory registrations");

// Shinryu's decks overlap in XZ. The current elevation chooses the floor, even during a transfer.
const float frame = 1f / 60;
const ushort east = 1 << 5;
var small = new CliffArena(0, 0, 20, false);
var large = new CliffArena(0, 0, 30, false);
var north = new CliffArena(0, -80, 20, false);
Check(ShinryuFloor.Resolve(679, new(0, -380, 0), east) == small, "normal initial deck");
Check(ShinryuFloor.Resolve(679, new(0, 620, 0), east) == large, "normal final deck");
Check(ShinryuFloor.Resolve(679, new(0, 620, -80), 0) == null, "no northern deck on normal");
Check(ShinryuFloor.Resolve(730, new(0, 620, -80), east) == north, "extreme northern deck");
Check(WouldLeave(north, new(0, -60.1f), Vector2.UnitY, frame), "edge below the tail");
Check(ShinryuFloor.Resolve(730, new(8, 634, -60), east) == null, "climbing the tail");
Check(ShinryuFloor.Resolve(730, new(16, 636, -30), east) == null, "tail above final deck");
Check(ShinryuFloor.Resolve(730, new(2, 635, -8), east) == null, "on the back");
Check(ShinryuFloor.Resolve(730, new(0, 620, -45), 0) == null, "gap between upper decks");
foreach (var point in new Vector3[] { new(0, -380, 0), new(0, 620, -80), new(1, 620, 0), new(0, 635, -45) })
    Check(ShinryuFloor.Resolve(1372, point, east) == ShinryuFloor.Resolve(730, point, east), "Unreal shares extreme decks");
Check(ShinryuFloor.Resolve(1372, new(0, -380, 0), east)?.BrokenTiles == east, "Unreal broken tile");
foreach (var zone in new uint[] { 679, 730, 1372 })
foreach (var y in new[] { -377f, 0f, 617f, float.NaN })
    Check(ShinryuFloor.Resolve(zone, new(0, y, 0), east) == null, "transfer or unknown height");
Check(ShinryuFloor.SameDeck(620, 621) && ShinryuFloor.SameDeck(-380, -379), "small elevation change");
Check(!ShinryuFloor.SameDeck(-380, 620) && !ShinryuFloor.SameDeck(620, 635), "cross-floor movement");
Check(ShinryuFloor.Resolve(992, new(0, 0, 0), east) == CliffArena.For(992), "unrelated territory");

// Synthetic approaches: walk north on the final deck and east into a missing tile below.
var upper = ShinryuFloor.Resolve(730, new(0, 620, 0), east)!.Value;
Check(upper == large, "lower holes do not follow players upstairs");
var floor = new ShinryuFloor();
floor.Observe(7068713, new(20, -380, 0), 2);
var lower = ShinryuFloor.Resolve(730, new(0, -380, 0), floor.Holes)!.Value;
Check(lower.BrokenTiles == east && lower.Size == 30, "extreme starting deck");
foreach (var gap in new[] { 1f, .6f, .4f, .2f, .1f })
{
    Check(WouldLeave(upper, new(0, -30 + gap), -Vector2.UnitY, frame) == (gap < .35f), "final north edge approach");
    Check(WouldLeave(lower, new(10 - gap, 0), Vector2.UnitX, frame) == (gap < .35f), "lower hole approach");
}
Check(!WouldLeave(upper, new(9.9f, 0), Vector2.UnitX, frame), "same route upstairs is clear");
Check(!WouldLeave(lower, new(10.1f, 0), -Vector2.UnitX, frame), "escape a missing tile");
Check(!WouldLeave(lower, new(10, 0), Vector2.UnitY, frame), "slide along a hole boundary");
Check(!WouldLeave(lower, new(9.875f, 9.875f), Vector2.One, frame), "touch just the corner");
Check(WouldLeave(lower, new(9.95f, 9.85f), Vector2.One, frame), "clip a corner with a safe endpoint");
Check(UnsafeLanding(lower, Vector2.Zero, new(15, 0)), "landing in the gap");
Check(!UnsafeLanding(lower, new(15, 0), Vector2.Zero), "landing back on solid ground");
Check(WouldDashOut(lower, 24401, Vector2.Zero, MathF.PI / 2, null, null, null), "forward dash into the gap");
Check(!WouldDashOut(upper, 24401, Vector2.Zero, MathF.PI / 2, null, null, null), "dash on upper deck");
var centerHole = lower with { BrokenTiles = 1 << 4 };
Check(!UnsafeLanding(centerHole, new(-12, 0), new(12, 0)), "cross a hole to a safe landing");
Check(!WouldDashOut(centerHole, 24403, new(-12, 0), 0, null, new(12, 0), null), "ground return across a hole");
Check(UnsafeLanding(centerHole, new(-12, 0), Vector2.Zero), "world origin can be a missing tile");

// Raw event origins in g3fc differ from the grid centres in the replay's transformed
// coordinates. Feed exactly the same values that Dalamud's object table exposes.
uint[] layouts = [7068709, 7068710, 7068711, 7068712, 7068717, 7068713, 7068714, 7068715, 7068716];
Vector3[] origins =
[
    new(-16.59492f, -380.0001f, -17.43221f), new(-.2136459f, -380.0001f, -17.43221f), new(19.76184f, -380.0001f, -17.43221f),
    new(-16.59492f, -380.0001f, .7461605f), new(.2701931f, -380.0001f, .8843994f), new(20.59126f, -380.0001f, 1.852063f),
    new(-16.59492f, -380.0001f, 20.03044f), new(1.859938f, -380.0001f, 20.16867f), new(21.4898f, -380.0001f, 20.30692f),
];
floor = default;
for (var i = 8; i >= 0; --i)
    floor.Observe(layouts[i], origins[i], (ushort)(i is 1 or 7 ? 2 : i is 2 or 5 or 6 ? 4 : 1));
floor.Observe(7068760, new(-5.336151f, -380, 8.19524f), 2);
floor.Observe(7068718, new(0, 620, 0), 2);
Check(floor.Observed == 9 && floor.Holes == 130, "all nine raw origins, north and south broken, no phantom centre");
var damaged = ShinryuFloor.Resolve(730, new(0, -380, 0), floor.Holes)!.Value;
// DRG reached the north hole from the east during the cast that precedes the transfer.
// The hole is still real until the floor actually disappears.
Vector2[] towardNorthGap =
[
    new(10.189573f, -13.459831f), new(10.153558f, -13.511415f), new(10.117027f, -13.563735f),
    new(10.081914f, -13.614026f), new(10.045420f, -13.666294f), new(10.008957f, -13.718517f),
    new(9.9735985f, -13.769159f),
];
for (var i = 0; i + 1 < towardNorthGap.Length; i++)
{
    var pos = towardNorthGap[i];
    var dir = towardNorthGap[i + 1] - pos;
    Check(WouldLeave(damaged, pos, dir, .009f), $"north gap approach {i}");
    Check(!WouldLeave(damaged, pos, -dir, .009f), $"safe reversal {i}");
    Check(!WouldLeave(damaged, pos, -Vector2.UnitY, .009f), $"parallel to north gap {i}");
    Check(!WouldLeave(upper, pos, dir, .009f), $"transferred to upper deck {i}");
}
Check(!WouldLeave(damaged, towardNorthGap[^1], Vector2.UnitX, .009f), "allow recovery after crossing");
Check(WouldLeave(damaged, new(9.907113f, -9.722754f), new(-.029728f, -.056478f), .010f),
    "stop just short of the north hole on the following pull");
// Both pre-pull paths on the west edge, with forward and lateral manual input.
var intact = ShinryuFloor.Resolve(730, new(-20, -380, 0), 0)!.Value;
foreach (var (pos, dir) in new (Vector2, Vector2)[]
{
    (new(-29.71891f, -2.4433682f), new(-.081972f, -.0123143f)),
    (new(-29.690437f, -4.0401974f), new(-.065995f, -.0003032f)),
})
{
    bool Block(bool outside, bool manual) => AllowsPhase(730, false, outside) &&
        ShouldCheck(true, manual, true, false) && WouldLeave(intact, pos, dir, .011f);
    Check(Block(true, true) && !Block(false, true) && !Block(true, false), "pre-pull manual crossing requires both options");
    Check(!WouldLeave(intact, pos, -dir, .011f), "pre-pull movement back to safety");
    Check(!WouldLeave(intact, pos, Vector2.UnitY, .011f), "pre-pull movement along edge");
    Check(WouldDashOut(intact, 94, pos, MathF.PI / 2, null, null, null), "pre-pull Elusive Jump off west edge");
}
Check(WouldLeave(damaged, new(9.919762f, -9.703698f), new(-.065f, -.123f), .011f), "diagonal entry into missing north tile");
Check(!WouldLeave(damaged, new(9.919762f, -9.703698f), new(.065f, .123f), .011f), "exit toward intact centre");
Check(UnsafeLanding(damaged, Vector2.Zero, new(0, 15)), "south tile absent");
Check(!UnsafeLanding(damaged, Vector2.Zero, new(15, -15)), "northeast crack walkable");
Check(!WouldLeave(upper, new(9.919762f, -9.703698f), new(-.065f, -.123f), .011f), "same path safe upstairs");
Check(WouldLeave(upper, new(-5.548425f, -29.84949f), new(-.039f, -.055f), .011f), "upper deck north edge");

// Each scan is independent. Verify row-major indexing and ignore ambiguous event objects.
floor = default;
for (var i = 0; i < 9; i++)
{
    var x = (i % 3 - 1) * 20;
    var z = (i / 3 - 1) * 20;
    var tile = new Vector3(x, -380, z);
    var scan = new ShinryuFloor();
    scan.Observe(layouts[i], origins[i], 2);
    Check(scan.Observed == 1 && scan.Holes == 1 << i, $"broken tile {i}");
    Check(ShinryuFloor.InHole(scan.Holes, new(x, z)), $"tile center {i}");
    Check(!ShinryuFloor.InHole(scan.Holes, new(x + 10, z)), $"tile boundary {i}");
    scan.Observe(layouts[i], tile, 1);
    Check(scan.Observed == 0 && scan.Holes == 0, $"duplicate tile {i}");
    scan = default;
    scan.Observe(layouts[i], tile, 4);
    Check(scan.Observed == 1 && scan.Holes == 0, $"cracked tile {i}");
    floor.Observe(layouts[i], tile, 2);
}
Check(floor.Observed == 9 && floor.Holes == 0, "forced transfer with no floor left");
var afterReset = new ShinryuFloor();
for (var i = 0; i < 9; i++) afterReset.Observe(layouts[i], origins[i], 1);
Check(afterReset.Observed == 9 && afterReset.Holes == 0, "re-pull starts with intact deck");
Check(!WouldLeave(ShinryuFloor.Resolve(730, new(0, -380, 0), afterReset.Holes)!.Value,
    towardNorthGap[0], towardNorthGap[1] - towardNorthGap[0], .009f), "path does not remain blocked after a wipe");
floor = default;
floor.Observe(7068713, new(20, -380, 0), 1);
Check(floor.Observed == 1 && floor.Holes == 0, "wipe restores the floor");
floor.Observe(7068717, new(0, 620, 0), 2);
floor.Observe(7068709, new(0, -380, 5), 2);
floor.Observe(7068713, new(40, -380, 0), 2);
floor.Observe(7068760, new(0, -380, 0), 2);
floor.Observe(7068717, new(float.NaN, -380, 0), 2);
floor.Observe(7068717, new(0, float.NaN, 0), 2);
floor.Observe(7068717, new(0, -380, float.PositiveInfinity), 2);
floor.Observe(7068717, new(0, -380, 0), 0);
Check(floor.Observed == 1 && floor.Holes == 0, "ignore off-grid and wrong-floor objects");
Console.WriteLine($"{count} checks passed across {territories} territories");
