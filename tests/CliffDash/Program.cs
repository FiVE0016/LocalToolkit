using System.Numerics;
using LocalToolkit;

var passed = 0;
var origin = new Vector2(80, 100);
var invalid = new Vector2(float.NaN, 1);
var actions = new HashSet<uint>();

void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    passed++;
}

void Predict(uint action, Vector2? expected, float facing = 0, Vector2? target = null,
    Vector2? ground = null, Vector2? input = null)
{
    var valid = CliffDash.TryDestination(action, origin, facing, target, ground, input, out var result);
    Check(expected.HasValue ? valid && Vector2.Distance(result, expected.Value) < 0.0001f : !valid,
        $"Unexpected prediction for {action} at {facing} facing: {valid}, {result}");
    if (valid) actions.Add(action);
}

foreach (uint id in new uint[] { 94, 24402 }) Predict(id, new(80, 85));
Predict(12983, new(80, 90));
foreach (uint id in new uint[] { 16010, 23918 }) Predict(id, new(80, 110));
foreach (uint id in new uint[] { 24401, 34684, 37008, 41600 })
    Predict(id, new(95, 100), MathF.PI / 2, input: -Vector2.UnitX);
Predict(94, new(95, 100), -MathF.PI / 2);
Predict(16010, null, float.NaN);
Predict(112, new(74, 92), target: new(83, 104));
Predict(7493, new(90, 100), target: new(77, 100));
Predict(7515, new(80, 115), MathF.PI / 2, target: new(80, 96));
Predict(112, null, target: origin);
Predict(7493, null);
Predict(7515, null, target: invalid);

foreach (uint id in new uint[] { 49078, 50473, 50474, 50475, 50476 })
{
    Predict(id, new(86, 108), input: new(3, 4));
    Predict(id, null);
}
Predict(49078, null, input: Vector2.Zero);
Predict(49078, null, input: invalid);

foreach (uint id in new uint[] { 2262, 7419, 11401, 24403, 44898, 45038, 45039, 45040, 45041 })
{
    Predict(id, new(89, 100), target: new(70, 100), ground: new(89, 100));
    Predict(id, null, input: Vector2.UnitX);
}
Predict(11401, null, ground: new(96, 100));
Predict(2262, null, ground: invalid);
Predict(24403, null, ground: origin);
Check(!CliffDash.TryDestination(2262, Vector2.One, 0, null, Vector2.Zero, null, out _), "Empty ground placeholder");

var contact = CliffDash.TargetContact(origin, new(100, 100), 0.5f, 6.5f);
Check(contact == new Vector2(93, 100), "Large boss contact, not center");
Check(CliffDash.TargetContact(origin, origin, 1, 1) == origin, "Already overlapping");
Check(CliffDash.TargetContact(origin, new(81, 100), 1, 5) == origin, "No backwards pull");
Check(CliffDash.TargetContact(origin, invalid, 1, 1) == null, "Invalid center");
Check(CliffDash.TargetContact(origin, Vector2.Zero, -1, 1) == null, "Invalid radius");
Check(CliffDash.TargetContact(origin, Vector2.Zero, 1, float.NaN) == null, "Nonfinite radius");

foreach (uint id in new uint[] { 96, 155, 7386, 7492, 7506, 11389, 12982, 16461, 16480, 18325, 22353, 22354,
    24295, 25753, 25762, 25777, 25835, 34646, 36926, 36934, 36951, 41595, 44893, 44930, 44931, 46604 })
{
    Check(CliffDash.IsTargetDash(id), $"Wrong target geometry for {id}");
    Predict(id, new(93, 100), target: contact);
    Predict(id, null);
}
Predict(16461, null, target: new(101, 100));
Predict(16461, null, target: origin);
Check(!CliffDash.IsTargetDash(7493), "Backstep uses center");
Check(!CliffDash.TryDestination(94, invalid, 0, null, null, null, out _), "Invalid origin");
// Return-to-origin jumps, ally pulls, ground damage and unsupported actions must not be mistaken for dashes.
foreach (uint id in new uint[] { 0, 92, 16478, 7571, 3569, 44932, uint.MaxValue })
    Predict(id, null, target: new(90, 100), ground: new(93, 100), input: Vector2.UnitX);
// Each hotbar bit must expire with the current frame and never hide another
// skill, a non-movement replacement, or a native reason such as cooldown.
var directional = CliffDash.DirectionalActions;
Check(directional.Length is > 0 and <= 32, "status mask capacity");
Check(CliffDash.RequiredJob(94) == 22 && CliffDash.RequiredJob(24401) == 39 &&
    CliffDash.RequiredJob(24402) == 39 && CliffDash.RequiredJob(16010) == 38 &&
    CliffDash.RequiredJob(37008) == 24 && CliffDash.RequiredJob(34684) == 42 &&
    CliffDash.RequiredJob(12983) == 0, "job-specific and duty actions");
Check(actions.Where(id => CliffDash.FacingDistance(id) != 0).ToHashSet().SetEquals(directional.ToArray()),
    "all and only fixed facing actions are configurable");
for (var index = 0; index < directional.Length; ++index)
{
    var id = directional[index];
    var mask = 1u << index;
    Check(CliffDash.FilterStatus(0, mask, id) == 581, $"unsafe action {id} becomes unavailable");
    Check(CliffDash.FilterStatus(0, 0, id) == 0, $"release {id} immediately when safe");
    Check(CliffDash.FilterStatus(582, mask, id) == 582, $"keep original restriction on {id}");
    Check(actions.All(other => other == id || CliffDash.FilterStatus(0, mask, other) == 0),
        $"do not disable other skills along with {id}");
    foreach (var mode in Enum.GetValues<DashDirection>())
    {
        var signed = CliffDash.FacingDistance(id);
        var length = Math.Abs(signed);
        var expected = mode switch
        {
            DashDirection.CharacterForward => new Vector2(0, length),
            DashDirection.CharacterBackward => new Vector2(0, -length),
            DashDirection.CameraForward => new Vector2(-length, 0),
            DashDirection.CameraBackward => new Vector2(length, 0),
            _ => new Vector2(0, signed),
        };
        Check(CliffDash.TryDestination(id, origin, 0, null, null, null, out var result, mode, MathF.PI / 2)
            && Vector2.Distance(result, origin + expected) < 0.001f, $"actual travel direction {id} {mode}");
    }
}
Check(CliffDash.FilterStatus(0, uint.MaxValue, 36953) == 0, "follow-up attacks remain available");
Check(CliffDash.TryDestination(94, origin, 0, null, null, null, out var fallback,
    DashDirection.CameraBackward, float.NaN) && fallback == new Vector2(80, 85), "ignore corrupt camera azimuth");
Check(CliffDash.TryDestination(112, origin, 0, new(83, 104), null, null, out var away,
    DashDirection.CameraForward, 0) && away == new Vector2(74, 92), "target-relative backstep retains original path");
Check(CliffDash.TryDestination(2262, origin, 0, null, new(84, 105), null, out var ground,
    DashDirection.CameraBackward, 0) && ground == new Vector2(84, 105), "ground point overrides direction settings");
Console.WriteLine($"Passed {passed} dash checks covering {actions.Count} distinct action IDs.");
