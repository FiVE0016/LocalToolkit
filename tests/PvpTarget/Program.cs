using static LocalToolkit.PvpTargetPolicy;
using static LocalToolkit.PvpMitigation;

var checks = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL " + label);
    checks++;
}

ExecutionTests.Run(Check);
ExecutionReceiptTests.Run(Check);
CadenceTests.Run(Check);
AwarenessTests.Run(Check);
RadarAlertTests.Run(Check);
RadarColorTests.Run(Check);
RadarLayoutTests.Run(Check);
TacticalTests.Run(Check);
MitigationTests.Run(Check);
GuardPolicyTests.Run(Check);
GuardImpactTests.Run(Check);
GuardWatchTests.Run(Check);
GuardBurstTests.Run(Check);
DuelTests.Run(Check);
GuardHitTests.Run(Check);
ManualGuardTests.Run(Check);
RecommendationTests.Run(Check);
AbilityTests.Run(Check);
WarriorTests.Run(Check);
WarriorMovementTests.Run(Check);
WarriorTimingTests.Run(Check);
HealerSupportTests.Run(Check);
AstrologianTests.Run(Check);
AstrologianAreaTests.Run(Check);
AllLimitsTests.Run(Check);
FullRotationTests.Run(Check);
PaladinTests.Run(Check);
TacticsTests.Run(Check);
MachinistTests.Run(Check);
SummonerTests.Run(Check);
ManualGroundTests.Run();
SelectedTargetTests.Run(Check);
RotationRangeTests.Run(Check);
ScatterRangeTests.Run(Check);
GroundRangeTests.Run(Check);
IconTests.Run(Check);
FinisherTests.Run();
ScatterTests.Run();
TurretTests.Run();
MatchTests.Run(Check);
MountTests.Run(Check);
Console.WriteLine("Finisher, Scattergun, turret, movement and match statistics tests passed.");

// CN PvP actions with a hostile target, used to check the reach of self buffs.
var attacks = new (uint Job, uint Action)[]
{
    (19, 29058), (21, 29074), (32, 29085), (37, 29098),
    (24, 29223), (28, 29231), (33, 29242), (40, 29256),
    (20, 29475), (22, 29486), (30, 29500), (34, 29523), (39, 29538), (41, 39157),
    (23, 29391), (31, 29402), (38, 29416),
    (25, 29649), (27, 29664), (35, 41486), (42, 39191),
};
foreach (var (job, attack) in attacks)
{
    Check(BasicAttack(job) == attack, $"PvP range check for job {job}");
    Check(!OffensiveSelf(attack), $"hostile action {attack} never targets self");
}
foreach (var job in new uint[] { 0, 1, 18, 26, 29, 36, uint.MaxValue })
    Check(BasicAttack(job) == 0, $"unknown or unsupported job {job}");
foreach (var action in new uint[] { 29080, 29082, 29095, 41438, 41511, 29253, 29258, 29481, 29496, 29507, 29511,
    29526, 29527, 29528, 29536, 39189, 29414, 29422, 29657, 41494, 39213 })
    Check(OffensiveSelf(action), $"allow offensive self action {action}");
foreach (var action in new uint[] { 0, SingleTarget, 1_000_004, 29054, 29055, 29056, 29057, 29415, 29485, 29513, 29711 })
    Check(!OffensiveSelf(action), $"exclude placeholder, defensive, movement and limit actions {action}");

const uint match = 1032;
Check(!Eligible(0, true, 0), "no player in an unknown territory");
foreach (uint skill in new uint[] {29482, 29483, 29484, 29485})
    Check(UseNormalAttack(20, skill) && !UseNormalAttack(31, skill), $"avoid stalling Monk on {skill}");
Check(UseNormalAttack(31, 29415) && !UseNormalAttack(20, 29415), "reserve Marksman's Spite");
foreach (uint skill in new uint[] {0, 29481, 29414, 29405, 29475, SingleTarget, 1_000_004})
    Check(!UseNormalAttack(20, skill) && !UseNormalAttack(31, skill), $"no substitution for {skill}");
Check(Eligible(match, true, 0), "enemy player in a match");
Check(!Eligible(match, false, 541), "no dummy in a match");
Check(!Eligible(match, false, 0), "exclude pets and other NPCs");
Check(Eligible(250, false, 541), "training dummy in the Wolves' Den");
Check(!Eligible(250, false, 540), "exclude other NPCs in the Den");
Check(!Eligible(250, true, 0) && !Eligible(250, true, 541), "never pick players during dummy practice");

bool Rotate(bool enabled = true, bool pvp = true, uint zone = match, bool practice = false, bool drawn = true,
    bool casting = false, bool queued = false, bool locked = false, bool guarding = false, bool manual = false) =>
    MayRotate(enabled, pvp, zone, practice, drawn, casting, queued, locked, guarding, manual);
Check(Rotate(), "ready for PvP");
Check(!Rotate(enabled: false), "disabled");
Check(!Rotate(pvp: false, practice: true), "practice cannot enable PvE rotation");
Check(!Rotate(zone: 0, practice: true), "unknown territory");
Check(!Rotate(zone: Den), "practice requires opt-in");
Check(Rotate(zone: Den, practice: true), "practice opt-in");
Check(!Rotate(zone: Den, practice: true, enabled: false), "practice is not a session toggle");
Check(!Rotate(drawn: false), "sheathed");
Check(!Rotate(casting: true), "already casting");
Check(!Rotate(queued: true), "preserve action queue");
Check(!Rotate(locked: true), "animation lock");
Check(!Rotate(guarding: true), "preserve Guard");
Check(!Rotate(manual: true), "respect manual action");
Check(!Rotate(zone: Den, practice: true, manual: true), "respect manual action during practice");

Check(ToggleMacro == "/ltpvp toggle", "hotbar macro is a single command with a space before its argument");
foreach (var start in new[] { false, true })
{
    Check(SessionEnabled(false, true, start, !start) == start, "login or reload applies startup preference");
    Check(!SessionEnabled(true, false, start, true), "logout disables live rotation");
    Check(!SessionEnabled(false, false, start, true), "no startup on title screen");
    Check(!SessionEnabled(true, true, start, false), "login defaults cannot undo a live pause");
    Check(SessionEnabled(true, true, start, true), "login defaults cannot stop a live rotation");
}
var macroArgument = ToggleMacro[(ToggleMacro.IndexOf(' ') + 1)..];
foreach (var initial in new[] { false, true })
{
    Check(SessionSwitch(" On ", initial) == true, $"on enables or keeps an enabled session from {initial}");
    Check(SessionSwitch("oFF", initial) == false, $"off stops or keeps a stopped session from {initial}");
    Check(SessionSwitch("  StaTus ", initial) == initial, $"status preserves session {initial}");
    Check(SessionSwitch("", initial) == initial && SessionSwitch("  ", initial) == initial,
        $"empty argument reports session {initial}");
    Check(SessionSwitch("ToGgLe  ", initial) == !initial, $"toggle ignores case and whitespace from {initial}");
    Check(SessionSwitch("toggle on", initial) is null && SessionSwitch("unknown", initial) is null,
        $"reject extra or unknown arguments from {initial}");
    var first = SessionSwitch(macroArgument, initial);
    Check(first == !initial, $"first macro press inverts session {initial}");
    var second = SessionSwitch(macroArgument, first == true);
    Check(second == initial, $"second macro press restores session {initial}");
    foreach (var whileSheathed in new[] { false, true })
    {
        bool Ready(bool? session, bool drawn) => MayRotate(session == true, true, match, false, drawn,
            false, false, false, false, false, whileSheathed);
        Check(Ready(first, true) == !initial && Ready(second, true) == initial,
            $"drawn rotation follows only the session, initial {initial}, sheathed setting {whileSheathed}");
        Check(Ready(first, false) == (!initial && whileSheathed) && Ready(second, false) == (initial && whileSheathed),
            $"sheathed rotation requires both switches, initial {initial}, sheathed setting {whileSheathed}");
    }
}

bool Sheathed(bool pvp = true, uint zone = match, bool practice = false, bool casting = false,
    bool queued = false, bool locked = false, bool guarding = false, bool manual = false) =>
    MayRotate(true, pvp, zone, practice, false, casting, queued, locked, guarding, manual, whileSheathed: true);
Check(Sheathed(), "sheathed option allows rotation in a PvP match");
Check(!Sheathed(pvp: false, practice: true), "sheathed option cannot enable PvE rotation");
Check(!Sheathed(zone: 0, practice: true), "sheathed option blocks an unknown territory");
Check(!Sheathed(zone: Den) && Sheathed(zone: Den, practice: true), "sheathed practice still requires opt-in");
Check(!Sheathed(zone: Den, practice: true, manual: true), "sheathed practice respects manual action");
Check(!Sheathed(casting: true), "sheathed option respects casting");
Check(!Sheathed(queued: true), "sheathed option preserves queue");
Check(!Sheathed(locked: true), "sheathed option respects animation lock");
Check(!Sheathed(guarding: true), "sheathed option preserves Guard");
Check(!Sheathed(manual: true), "sheathed option respects manual action");

Check(EffectiveHp(5000, 10000, 20, .5) == 14000, "scale HP and shield together");
Check(EffectiveHp(5000, 10000, 150, 1) == 20000, "shields above maximum HP");
Check(EffectiveHp(5000, 10000, -1, 1) == 5000, "invalid shield cannot reduce HP");
Check(EffectiveHp(uint.MaxValue, uint.MaxValue, 100, 1) == 2.0 * uint.MaxValue, "no integer overflow");
Check(double.IsPositiveInfinity(EffectiveHp(0, 10000, 50, 1)), "shield cannot revive a dead target");
Check(double.IsPositiveInfinity(EffectiveHp(1, 0, 0, 1)), "unknown maximum HP");
foreach (var factor in new[] { -1.0, 0, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
    Check(double.IsPositiveInfinity(EffectiveHp(100, 100, 0, factor)), $"invalid damage multiplier {factor}");

Rank Pick(bool prefer, params Rank[] candidates)
{
    Rank best = default;
    foreach (var candidate in candidates)
        if (candidate.BetterThan(best, prefer)) best = candidate;
    return best;
}

var selected = new Rank(12000, true, 12, 1);
var low = new Rank(8000, false, 20, 2);
var near = new Rank(8000, false, 5, 3);
var tie = new Rank(8000, false, 5, 4);
Check(Pick(false).Id == 0, "no target when empty");
Check(Pick(false, selected, low) == low, "effective HP before current target");
Check(Pick(true, low, selected) == selected, "explicit priority beats lower effective HP");
Check(Pick(true, low, near) == near, "without a selection prefer closer among equal HP");
Check(Pick(false, near, selected with { Hp = 8000 }).Current, "current target breaks equal HP before distance");
Check(Pick(false, tie, near) == near && Pick(false, near, tie) == near, "stable final tie by ID");
Check(Pick(false, low, selected with { Distance = 0 }) == low, "range alone cannot beat lower HP");
foreach (var invalid in new[]
{
    selected with { Hp = double.NaN }, selected with { Hp = double.PositiveInfinity },
    selected with { Distance = float.NaN }, selected with { Distance = float.PositiveInfinity },
})
{
    Check(Pick(true, invalid).Id == 0, "reject invalid first candidate");
    Check(Pick(true, low, invalid) == low, "invalid selection cannot displace valid target");
}

Rank Enemy(uint action, uint hp, int shield, bool current, params uint[] statuses) =>
    new(EffectiveHp(hp, 60000, shield, DamageTaken(action, statuses, [])), current, 8, 5);
Check(Pick(false, low, Enemy(29402, 4000, 10, true)) == low, "shield reverses raw HP order");
Check(Pick(false, low, Enemy(29402, 5000, 0, true, 4096)) == low, "mitigation reverses raw HP order");
Check(Pick(false, low, Enemy(29402, 9000, 0, false, 4476)).Id == 5, "vulnerability reverses raw HP order");
Check(Pick(false, low, Enemy(29402, 1000, 0, true, 3054)) == low, "Guard discourages a normal attack");
Check(Pick(false, low, Enemy(29405, 1000, 0, true, 3054)).Id == 5, "Drill can finish the guarded target");
Check(Pick(true, low, Enemy(29405, 1, 0, true, 1302)) == low, "immunity overrides current preference");
Check(Pick(true, Enemy(29402, 1, 0, true, 3039), Enemy(29402, 0, 0, false)).Id == 0,
    "no fallback when every target is invalid");

Console.WriteLine($"PvP targeting: {checks} checks passed");
