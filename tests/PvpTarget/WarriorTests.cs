using static LocalToolkit.PvpTargetPolicy;
using War = LocalToolkit.PvpWarriorPolicy;
using LocalToolkit;

internal static class WarriorTests
{
    internal static void Run(Action<bool, string> check)
    {
        const ulong self = 11;
        foreach (uint key in new uint[] { SingleTarget, War.HeavySwing, 29075, 29076, War.InnerChaos, War.FellCleave,
                     War.Onslaught, War.Rend, War.Blota, War.Orogeny, War.Cyclone, War.Ruination, War.Wrath,
                     War.Scream, War.Bloodwhetting, War.Rampart, War.Rampage, War.FullSwing,
                     PvpAbilityPolicy.Recuperate, PvpAbilityPolicy.Sprint })
        {
            check(War.DeferInput(key, false, 0, 0, self) && War.DeferInput(key, false, 0, 0xE0000000, self) &&
                War.DeferInput(key, false, 12, 12, self) && War.DeferInput(key, false, 12, 0, self) &&
                War.DeferInput(key, false, 12, self, self), $"WAR observe empty, visible and self inputs {key}");
            check(!War.DeferInput(key, true, 12, 12, self) && !War.DeferInput(key, true, 0, self, self) &&
                !War.DeferInput(key, false, 0, 13, self) && !War.DeferInput(key, false, 12, 13, self),
                $"WAR protect soft and explicit third-party targets {key}");
            check(War.AfterInput(1200, 1100, key, false, false) == 1200 &&
                War.AfterInput(1200, 1300, key, false, false) == 1200 &&
                War.AfterInput(1200, 1300, key, true, false) == 1800,
                $"WAR failed presses never renew a hold, queued actions keep full grace {key}");
        }
        foreach (uint key in new uint[] { 0, PvpAbilityPolicy.Guard, PvpAbilityPolicy.Purify, PvpAbilityPolicy.Elixir,
                     PvpAbilityPolicy.RoleSlot, 29402, 1_000_004 })
            check(!War.DeferInput(key, false, 0, 0, self), $"WAR protect emergency and unrelated inputs {key}");
        foreach (uint id in new uint[] { War.HeavySwing, 29075, 29076, War.InnerChaos, War.FellCleave,
                     War.Onslaught, War.Rend, War.Blota, War.Orogeny, War.Cyclone, War.Ruination, War.Wrath,
                     War.Rampage, War.FullSwing })
            check(War.AfterInput(0, 1000, id, true, true) == 1200 &&
                War.AfterInput(1500, 1000, id, true, true) == 1500,
                $"WAR sent attack gets short grace without cutting an existing hold {id}");
        foreach (uint id in new uint[] { SingleTarget, War.Scream, War.Bloodwhetting, War.Rampart,
                     PvpAbilityPolicy.Recuperate, PvpAbilityPolicy.Sprint })
            check(War.AfterInput(0, 1000, id, true, true) == 1500, $"WAR full grace for utility or unresolved input {id}");
        check(!MayRotate(true, true, 431, false, true, false, false, false, false, true) &&
            !MayRotate(true, true, 431, false, true, false, true, false, false, false),
            "accepted manual inputs and queued actions still pause automatic attacks");
        foreach (uint reserved in new uint[] { 29079, 29084, 29083, 43244 })
        {
            check(WarriorNeedsStep(21, reserved, true), $"WAR manual recommendation {reserved}");
            check(!WarriorNeedsStep(21, reserved, false), $"keep WAR manual input {reserved}");
            check(!WarriorNeedsStep(19, reserved, true), $"no WAR fallback for PLD {reserved}");
            check(!OffensiveSelf(reserved), $"reserved WAR action {reserved}");

            uint previous = 0;
            foreach (uint expected in new uint[] { 29074, 29075, 29076, 29074, 29075, 29076 })
            {
                var next = WarriorNeedsStep(21, reserved, true) ? WarriorStep(previous, 10, false) : reserved;
                check(next == expected, $"repeated recommendation {reserved}, step {expected}");
                previous = next;
            }
        }
        foreach (uint id in new uint[] { 0, 29074, 29075, 29076, 29077, 29078, 29080, 29081, 29082, 29736, 41432, 41433, SingleTarget })
            check(!WarriorNeedsStep(21, id, true), $"keep valid or paused WAR button {id}");
        foreach (uint id in new uint[] { 29736, 41433 })
            check(OffensiveSelf(id), $"WAR self-centered follow-up {id}");
        foreach (uint id in new uint[] { 29077, 29078, 41432 })
            check(!OffensiveSelf(id), $"WAR enemy follow-up {id}");
        foreach (float time in new[] { 0, -1, float.NaN, float.PositiveInfinity })
            check(WarriorStep(29075, time, false) == 29074, $"expired or invalid combo {time}");
        foreach (uint id in new uint[] { 0, 29074, 29075, 29076, 29475 })
            check(WarriorStep(id, 5, true) == 29078, $"Inner Release replaces combo {id}");
        check(WarriorStep(29475, 10, false) == 29074, "ignore other combos");
        check(WarriorStep(29074, .1f, false) == 29075, "manual Heavy Swing continued");
        check(WarriorStep(29075, .1f, false) == 29076, "manual Maim continued");
        var options = new War.Options(true, true, true, true, true);
        foreach (var (action, source, status) in new[] { (29077u, 29081u, 4284u), (41432u, 29084u, 4285u),
                     (29736u, 29082u, 1992u), (41433u, 29083u, 4286u) })
        {
            check(War.BaseButton(action) == source && War.Ready(action, action, [status], options) &&
                !War.Ready(action, source, [status], options) && !War.Ready(action, action, [], options) &&
                !War.Ready(action, action, [status], default), $"WAR proc requires enabled preset, status and real change {action}");
        }
        foreach (var id in new[] { War.Onslaught, War.Rend, War.Scream, 43244u, War.HeavySwing, War.InnerChaos, War.Ruination })
            check(War.Extended(id, id, true, true) == 0, $"WAR extended probe never casts dash, raw LB or melee {id}");
        foreach (var id in new[] { War.Cyclone, War.Wrath, War.Blota })
        {
            check(War.Extended(id, id, true, true) == id && War.Extended(id, id, false, true) == 0 &&
                War.Extended(id, id, true, false) == 0, $"WAR enabled extended skill {id}");
            foreach (var invalid in new uint[] { 0, 1_000_000, 29402 })
                check(War.Extended(id, invalid, true, true) == 0, $"WAR wait for valid recommendation {invalid}");
        }
        check(War.Extended(War.Blota, War.Rend, true, true) == 0 && War.Extended(War.Blota, War.Bloodwhetting, true, true) == 0,
            "WAR respects Wrath pull timing even when an extended target exists");
        foreach (uint id in new uint[] { War.Blota, War.HeavySwing, War.Bloodwhetting, War.Rend, War.Onslaught })
            check(War.Extended(War.Blota, id, false, true, true) == War.Blota &&
                War.Extended(War.Blota, id, true, true, true) == War.Blota &&
                War.Extended(War.Blota, id, false, true) == 0 && War.Extended(War.Blota, id, false, false, true) == 0,
                $"WAR only a ready Frontline opener may pull before combat {id}");
        foreach (uint id in new uint[] { 0, SingleTarget, 29402, War.Scream, War.Rampart, War.InnerChaos })
            check(War.Extended(War.Blota, id, false, true, true) == 0 && War.Extended(War.Blota, id, true, true, true) == 0,
                $"WAR opener protects priority or invalid recommendations {id}");
        foreach (var id in new[] { War.Rend, War.Onslaught, War.Cyclone, War.Wrath, War.Scream })
            check(War.Extended(id, id, false, true, true) == 0, $"WAR pull option cannot open with other skills {id}");
        check(War.CanPull(5.01f, [], []) && War.CanPull(15, [], []) && War.CanPull(10, [3119], [3120]),
            "WAR valid pull just beyond melee, at maximum range and within Sage field exception");
        foreach (float edge in new[] { -1f, 0f, 5f, 15.01f, float.NaN, float.PositiveInfinity })
            check(!War.CanPull(edge, [], []), $"WAR reject invalid, close or distant pull {edge}");
        foreach (uint status in new uint[] { 1343, 3024, 4284 })
            check(!War.CanPull(10, [], [status]), $"WAR no pull while incapacitated or holding Inner Chaos {status}");
        foreach (uint status in new uint[] { 1301, 1302, 3039, 3119, 1343, 3054, 3673, War.Release, 1320, 1355,
                     1512, 1983, 1984, 2663, 3248, 4096, 4235, 4477, 4620, 5176 })
            check(!War.CanPull(10, [status], []), $"WAR avoid protected or immobilized pull target {status}");
        foreach (var radius in new[] { 6f, 10f })
            check(War.Covers(radius + .5f, .5f, radius) && !War.Covers(radius + .6f, .5f, radius) &&
                !War.Covers(float.NaN, .5f, radius) && !War.Covers(5, float.PositiveInfinity, radius),
                $"WAR actual effect radius without melee clamp {radius}");
        check(!War.Covers(1, .5f, 0) && !War.Covers(1, .5f, 15), "WAR circle never accepts unknown radius");
        check(War.CanScream(3000, 3000, War.Scream, []) && !War.CanScream(0, 0, War.Scream, []) &&
            !War.CanScream(2999, 3000, War.Scream, []) && !War.CanScream(3000, 3000, War.Wrath, []) &&
            !War.CanScream(3000, 3000, War.Scream, [1343]) && !War.CanScream(3000, 3000, War.Scream, [1303]) &&
            !War.CanScream(3000, 3000, War.Scream, [4286]), "WAR only use full gauge before transformation");
        check(War.UseScream(5, false, 1, 100, 100) && War.UseScream(12, true, 1, 100, 100) &&
            War.UseScream(12, false, 2, 100, 100) && War.UseScream(12, false, 1, 50, 100) &&
            !War.UseScream(5.1f, false, 1, 51, 100) && !War.UseScream(12.1f, true, 4, 1, 100) &&
            !War.UseScream(5, true, 0, 100, 100) && !War.UseScream(float.NaN, false, 3, 10, 100),
            "WAR Scream single close enemy, Guard, grouped targets or low HP within 12y");
        check(War.InSector(new(0, 1), new(2, 3)) && !War.InSector(new(0, 1), new(4, 2)) &&
            !War.InSector(new(0, 1), new(0, -1)) && !War.InSector(default, default), "WAR sector excludes rear or invalid targets");
        check(War.Swing(true, 0, 60000) && !War.Swing(true, 1, 60000) && !War.Swing(false, 0, 60000) &&
            War.Swing(false, 2, 8000) && !War.Swing(true, 0, double.PositiveInfinity), "WAR avoid nonlethal knockback of focus targets");
        check(!PvpAbilityPolicy.GuardAllowed([War.Release]) && PvpAbilityPolicy.CanHeal(30, 100, 2000, 50),
            "WAR Inner Release prevents Guard without blocking self healing");
    }
}
