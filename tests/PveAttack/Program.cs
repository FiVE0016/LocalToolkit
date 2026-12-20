using System.Numerics;
using LocalToolkit;
using static LocalToolkit.PveAttackPolicy;

var checks = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL " + label);
    ++checks;
}

const ulong a = 0x4000_0011, b = 0x4000_0012, c = 0x4000_0013, ally = 0x1000_0007;
foreach (uint job in new uint[] { 5, 23, 31, 38 })
    Check(PhysicalRanged(job) && Range(job) == 25f, $"physical ranged {job}");
foreach (uint job in new uint[] { 19, 20, 21, 24, 25, 27, 28, 33, 35, 36, 40, 41, 42 })
    Check(!PhysicalRanged(job) && Range(job) == 3f, $"short-range auto-attack {job}");

float Gap(float x, float y = 0, float z = 0) => Distance(Vector3.Zero, 0.5f, new(x, y, z), 1.5f);
Check(Gap(3, 0, 4) == Range(19) && Gap(5.01f) > Range(19), "horizontal range uses both hitbox radii");
Check(Gap(27) == Range(31) && Gap(27.01f) > Range(31), "shot boundary");
Check(Gap(18) <= Range(38) && Gap(18) > Range(27), "job change to caster shortens range");
Check(Gap(0.5f) == 0 && Gap(0, -4) > Range(19), "overlap and vertical separation");
foreach (var radius in new[] { -1f, float.NaN, float.PositiveInfinity })
{
    Check(Distance(Vector3.Zero, radius, Vector3.One, 1) > 25, "invalid player radius");
    Check(Distance(Vector3.Zero, 1, Vector3.One, radius) > 25, "invalid enemy radius");
}

var p = new PveAttackPolicy();
Check(p.Choose(0, 0, 0, 0, 0, false, 0) == 0, "no eligible enemies");
Check(p.Choose(0, 0, 0, 0, c, false, 0) == c, "nearest eligible enemy");
p.NoteRotation(a, 100);
foreach (var id in new ulong[] { 0, 0xE0000000, ulong.MaxValue })
    p.NoteRotation(id, 300);
Check(p.Rotation(99) == 0 && p.Rotation(100) == a, "ignore future rotation requests");
Check(p.Choose(0, 0, p.Rotation(3600), b, c, false, 3600) == a, "fresh rotation beats a hit and distance");
Check(p.Choose(0, 0, p.Rotation(3601), b, c, false, 3601) == b, "expired or invalid rotation falls back to hit");
p.NoteRotation(b, 3700);
Check(p.Rotation(3701) == b, "latest target replaces old request");

// Only a temporary target may follow a rotation switch. Losing eligibility
// ends the hold immediately, even when a new target was just claimed.
p.Claim(a, 4000);
Check(p.Choose(a, 0, b, c, c, true, 4449) == a, "avoid rapid target switches");
Check(p.Choose(a, 0, b, c, c, true, 4450) == b, "switch once the hold expires");
Check(p.Choose(a, 0, 0, 0, c, true, 4451) == a, "nearer enemy alone does not cause churn");
Check(p.Choose(a, a, b, c, c, true, 4452) == a, "new manual lock overrides existing claim");
p.Claim(b, 4500);
Check(p.Choose(b, 0, a, 0, c, false, 4501) == a, "lost temporary target no longer blocks a valid one");
Check(p.Choose(b, 0, 0, 0, 0, false, 4501) == 0, "lost temporary target with no fallback");

// A click on the same actor won't produce an ID change. The manual event
// must transfer ownership even when the polling path still sees that ID.
p.Accepted(b);
p.Observe(b, 4510);
Check(p.Temporary == b && p.Started == b, "normal observation retains ownership");
p.Manual(b, 4520);
p.Observe(b, 4530);
Check(p.Temporary == 0 && p.Started == 0 && p.Rotation(4530) == 0, "same-target click relinquishes ownership");
Check(p.Choose(b, 0, a, a, c, true, 6000) == b, "manual selection beats rotation after hold");
Check(p.Choose(b, 0, a, a, c, false, 6001) == 0, "out-of-range manual enemy forbids retargeting");
Check(p.Choose(0, b, a, a, c, false, 6002) == 0, "missing lock forbids selection");
Check(p.Choose(c, b, a, a, c, true, 6003) == 0, "conflicting lock forbids attack");
p.Claim(c, 6100);
p.Accepted(c);
p.Observe(ally, 6101);
Check(p.Temporary == 0 && p.Started == 0, "external change to ally releases temporary enemy");
Check(p.Choose(ally, 0, a, b, c, false, 6102) == 0, "friendly or interactive target veto");
Check(p.Choose(ally, ally, a, b, c, false, 6103) == 0, "locked ally also vetoes attack");

p.Claim(a, 7000);
p.Accepted(a);
p.Observe(0, 7010);
Check(p.Temporary == 0 && p.Started == 0 && p.Waiting(7010), "observed deselection drops ownership");
p.Observe(0, 8000);
Check(p.Choose(0, 0, b, c, a, false, 9009) == 0 && !p.TryStart(b, false, 9009), "pause after clearing");
Check(p.Choose(0, 0, b, c, a, false, 9010) == b, "empty frames do not extend the two-second pause");
p.Manual(0, 9100);
p.Release();
Check(p.Waiting(11099) && !p.Waiting(11100), "cleanup respects manual clear");
p.Manual(0, 11200);
p.Manual(b, 11201);
Check(p.Choose(b, b, a, a, c, true, 11202) == b, "manual reselection ends the pause immediately");

// The client command toggles auto-attack. Never send it while already active.
p.Reset();
Check(!p.TryStart(0, false, 0) && !p.TryStart(a, true, 0), "ignore no target and already active");
Check(p.TryStart(a, false, 0) && p.Started == 0, "request alone does not claim activation");
Check(!p.TryStart(a, false, 1199) && p.TryStart(a, false, 1200), "retry boundary after rejection");
p.Accepted(a);
Check(!p.TryStart(a, true, 2400) && p.Started == a, "never toggle off a running attack");
p.Observe(b, 2500);
Check(p.Started == 0, "activation ownership is tied to the original target");
p.Claim(b, 2600);
p.Accepted(b);
p.Release();
Check(p.Temporary == 0 && p.Started == 0, "release both claims");
p.Manual(0, 2700);
p.NoteRotation(c, 2710);
p.Reset();
Check(!p.Waiting(2720) && p.Rotation(2720) == 0 && p.TryStart(b, false, 2720), "fresh state after reset");

Console.WriteLine($"PvE auto-attack policy tests passed ({checks} checks).");
