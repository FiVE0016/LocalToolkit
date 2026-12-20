using LocalToolkit;
using static LocalToolkit.PveHpFloor;

var checks = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL " + label);
    ++checks;
}

foreach (byte type in new byte[] { 3, 5, 6 })
{
    Check(HitEffect(type, 0, 1, 0), $"damage, block or parry {type}");
    Check(HitEffect(type, 0x40, 0, 1), $"high damage byte {type}");
    Check(HitEffect(type, 0x10, 0, 0), $"immune flag {type}");
    Check(!HitEffect(type, 0, 0, 1), $"zero damage without the high byte flag {type}");
    Check(!HitEffect(type, 0x40, 0, 0), $"zero damage with the high byte flag {type}");
    foreach (byte flags in new byte[] { 0x02, 0x04, 0x06, 0x80, 0x90 })
        Check(!HitEffect(type, flags, 100, 0), $"ignore absorption or effect on source {type}/{flags}");
}
Check(HitEffect(7, 0, 0, 0), "immune effect");
Check(!HitEffect(7, 0x80, 151, 0), "immune effect on attacker");
foreach (byte type in new byte[] { 0, 1, 2, 4, 8, 14, 24, 74, 75 })
    Check(!HitEffect(type, 0, 10, 0), $"non-damage or partial immunity {type}");

Check(Eligible(1, 1_000, 0, false), "one HP");
Check(Eligible(999, 1_000, 0, false), "a floor can occur above low HP");
Check(!Eligible(0, 1_000, 0, false), "zero HP requires no observation");
Check(!Eligible(1, 0, 0, false), "unknown max HP");
Check(!Eligible(1_000, 1_000, 0, false), "full HP");
Check(!Eligible(1_001, 1_000, 0, false), "invalid sample");
Check(!Eligible(1, 1_000, 1, false), "shield");
Check(!Eligible(1, 1_000, 0, true), "striking dummy");

const ulong a = 0x4000_0011, b = 0x4000_0012;
var one = new FloorSample(101, 201, 8, 5_000_000, 1);
var boss = new FloorSample(102, 202, 9, 5_000_000, 1_250_000);
var tracker = new PveHpFloor();
FloorSample? Read(ulong id) => id == a ? one : id == b ? boss : null;

// A single area attack can affect multiple enemies. Evidence must stay per spawn.
foreach (var id in new[] { a, b })
{
    var sample = Read(id)!.Value;
    tracker.Hit(id, sample, 1, 0);
    tracker.Hit(id, sample, 2, 900);
}
tracker.Refresh(1_799, Read);
Check(tracker.Locked.Count == 0, "allow HP updates after the hit");
tracker.Refresh(1_800, Read);
Check(tracker.Locked.SetEquals([a]), "only the one-HP target qualifies after two hits");
tracker.Hit(b, boss, 3, 2_400);
tracker.Refresh(3_299, Read);
Check(!tracker.Matches(b, boss), "higher floor still settling");
tracker.Refresh(3_300, Read);
Check(tracker.Locked.SetEquals([a, b]), "multiple floors can coexist");
tracker.Refresh(3_301, id => id == a ? null : boss);
Check(tracker.Locked.SetEquals([b]), "despawn removes only the missing target");
tracker.Reset();
tracker.Refresh(3_302, Read);
Check(tracker.Locked.Count == 0, "territory change clears active locks");

tracker.Hit(a, one, 11, 0);
tracker.Hit(a, one, 11, 1_000);
tracker.Refresh(2_000, Read);
Check(!tracker.Matches(a, one), "a duplicate receipt cannot confirm a hit");
tracker.Reset();
tracker.Hit(b, boss, 11, 0);
tracker.Hit(b, boss, 12, 1_000);
tracker.Hit(b, boss, 11, 2_500);
tracker.Refresh(3_500, Read);
Check(!tracker.Matches(b, boss), "a delayed duplicate after another hit is still a duplicate");
tracker.Reset();
tracker.Hit(a, one, 0, 0);
tracker.Hit(a, one, 0, 1_000);
tracker.Refresh(2_000, Read);
Check(tracker.Matches(a, one), "unavailable sequence numbers are not duplicate identifiers");
tracker.Reset();
tracker.Hit(b, boss, 12, 0);
tracker.Hit(b, boss, 13, 200);
tracker.Hit(b, boss, 14, 2_500);
tracker.Refresh(3_500, Read);
Check(!tracker.Matches(b, boss), "a burst and one later impact are not three independent hits");
tracker.Reset();
tracker.Hit(b, boss, 15, 0);
tracker.Hit(b, boss, 16, 1_000);
tracker.Hit(b, boss, 17, 2_300);
tracker.Refresh(3_500, Read);
Check(!tracker.Matches(b, boss), "time passing alone cannot confirm a short burst");
tracker.Reset();
tracker.Hit(a, one, 18, 0);
tracker.Hit(a, one, 19, 6_001);
tracker.Refresh(7_000, Read);
Check(!tracker.Matches(a, one), "isolated hits outside the watch window");
tracker.Reset();
tracker.Hit(a, one, 20, 0);
tracker.Hit(a, one, 21, 1_000);
tracker.Reset();
tracker.Refresh(2_000, Read);
Check(!tracker.Matches(a, one), "zoning also drops pending confirmations");

void LockBoss()
{
    tracker.Reset();
    tracker.Hit(b, boss, 31, 0);
    tracker.Hit(b, boss, 32, 1_200);
    tracker.Hit(b, boss, 33, 2_400);
    tracker.Refresh(3_300, Read);
    Check(tracker.Matches(b, boss), "floor fixture");
}

foreach (var changed in new[]
{
    boss with { Hp = boss.Hp - 1 }, boss with { Hp = boss.Hp + 1 }, boss with { MaxHp = boss.MaxHp + 1 },
    boss with { BaseId = 103 }, boss with { NameId = 203 }, boss with { Slot = 10 },
})
{
    LockBoss();
    Check(!tracker.Matches(b, changed), $"do not inherit lock before refresh {changed}");
    tracker.Refresh(3_400, _ => changed);
    Check(!tracker.Locked.Contains(b), $"HP or spawn identity changed {changed}");
    LockBoss();
    tracker.Hit(b, changed, 34, 3_500);
    Check(!tracker.Locked.Contains(b), $"new hit also invalidates old observation {changed}");
}

tracker.Reset();
tracker.Hit(b, boss, 41, 0);
tracker.Hit(b, boss, 42, 1_000);
tracker.Hit(b, boss, 43, 2_500);
tracker.Refresh(3_200, _ => boss with { Hp = boss.Hp - 1 });
tracker.Refresh(3_500, Read);
Check(!tracker.Matches(b, boss), "a one-HP dip then heal during settling breaks the plateau");

LockBoss();
tracker.Refresh(17_399, Read);
Check(tracker.Matches(b, boss), "quiet period measured from last impact");
tracker.Refresh(17_400, Read);
Check(!tracker.Matches(b, boss), "allow the regular rotation to recheck");
tracker.Hit(b, boss, 44, 17_500);
Check(tracker.Matches(b, boss), "close recheck after one more hit");
tracker.Refresh(18_000, _ => boss with { Hp = boss.Hp - 1 });
Check(!tracker.Locked.Contains(b), "recheck dealt damage so resume immediately");
LockBoss();
tracker.Refresh(32_401, Read);
tracker.Hit(b, boss, 45, 33_000);
tracker.Refresh(34_000, Read);
Check(!tracker.Matches(b, boss), "expired observation must collect new evidence");
LockBoss();
tracker.Hit(b, boss, 46, 32_401);
Check(!tracker.Matches(b, boss), "first hit after a long gap can arrive before refresh");
LockBoss();
tracker.Hit(b, boss, 47, 15_000);
tracker.Refresh(17_400, Read);
Check(tracker.Matches(b, boss), "other attackers postpone the quiet recheck");

tracker.Reset();
for (ulong id = 1; id <= 65; ++id)
{
    tracker.Hit(id, one, 51, 0);
    tracker.Hit(id, one, 52, 1_000);
}
tracker.Refresh(2_000, _ => one);
Check(tracker.Locked.Count == 64 && !tracker.Locked.Contains(65), "the observation table is bounded");
tracker.Refresh(2_100, _ => null);
tracker.Hit(65, one, 53, 2_200);
tracker.Hit(65, one, 54, 3_200);
tracker.Refresh(4_200, _ => one);
Check(tracker.Locked.SetEquals([65]), "disappearing actors free capacity");

Check(AtLimit(20, 5, 0, 400) && !AtLimit(20, 5, 0, 0), "zero HP and unavailable HP are distinct");
Check(AtLimit(887, 11338, 249, 1000) && !AtLimit(887, 11338, 250, 1000), "strict 25% encounter threshold");
Check(!AtLimit(887, 11339, 1, 1000) && !AtLimit(888, 11338, 1, 1000), "never share thresholds with an unrelated boss");
Check(AtLimit(1323, 19287, 1, 1000) && AtLimit(1323, 19288, 1, 1000) &&
    !AtLimit(1323, 19288, 2, 1000) && !AtLimit(1324, 19287, 1, 1000), "known one-HP phase");
Check(!AtLimit(887, 11338, uint.MaxValue - 1, uint.MaxValue), "comparison cannot overflow");
var threat = new LostThreat();
for (var t = 0; t < 1200; t += 200)
    Check(!threat.Sustained(a, 20, t), "ignore temporary focus");
Check(threat.Sustained(a, 20, 1200), "stable enmity loss");
Check(!threat.Sustained(a, 21, 1400) && !threat.Sustained(b, 21, 1600), "enemy or victim switch resets the timer");
Check(!threat.Sustained(b, 21, 4000), "missing observations cannot trigger Provoke");
Console.WriteLine($"PvE HP floor tests passed ({checks} checks).");
