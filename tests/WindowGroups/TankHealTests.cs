using System.Reflection;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    private static void TestTankHealTiming()
    {
        var type = kit.GetType("LocalToolkit.Configuration", true)!;
        var evaluate = kit.GetType("LocalToolkit.TankHealManager", true)!
            .GetMethod("Evaluate", BindingFlags.Static | BindingFlags.NonPublic)!;
        var legacy = JsonConvert.DeserializeObject("""{"Version":18,"ReserveTankInvulnerability":true}""", type)!;
        var settings = type.GetMethod("Copy", B)!.Invoke(legacy, null)!;
        bool? Hold(uint job, uint status, float remaining, uint hp = 50, uint max = 100) =>
            (bool?)evaluate.Invoke(null, [settings, job, status, remaining, hp, max]);

        var cases = new (uint Job, uint Status, string Field, int Default, int Custom)[]
        {
            (21, 409, "HolmgangHealTenths", 25, 1),
            (32, 810, "LivingDeadHealTenths", 0, 10),
            (32, 811, "WalkingDeadHealTenths", 40, 37),
            (32, 3255, "RebirthHealTenths", 25, 68),
            (37, 1836, "SuperbolideHealTenths", 25, 100),
        };
        Check(Read(settings, "TankHealTiming") is false && Read(settings, "WalkingDeadRescue") is true &&
            cases.All(c => Equals(Read(settings, c.Field), c.Default) && Hold(c.Job, c.Status, 8) == null),
            "legacy tank invulnerability preferences never opt into healer timing");
        Write(settings, "TankHealTiming", true);
        Check(Hold(32, 810, 0.01f) is true && Hold(32, 810, 0) == null,
            "zero threshold holds Living Dead through the first stage only");
        Check(Hold(32, 811, 4) is false && Hold(32, 811, 4.01f) is true &&
            Hold(32, 3255, 4) is true && Hold(32, 3255, 2.5f) is false,
            "Walking Dead and Undead Rebirth have independent defaults");
        Check(Hold(19, 82, 8) == null && Hold(37, 409, 8) == null && Hold(21, 1836, 8) == null &&
            Hold(32, 0, 4) == null && Hold(0, 811, 2, 1) == null,
            "Paladin, unrelated effects and mismatched jobs keep original healer decisions");
        foreach (var seconds in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity, 0f, -1f })
            Check(Hold(32, 811, seconds, 1) == null, "invalid or expired status never triggers rescue");
        Check(Hold(32, 811, 2, 0) == null && Hold(32, 811, 2, 1, 0) == null,
            "dead or uninitialized players are ignored before rescue checks");

        Write(settings, "WalkingDeadHealTenths", 0);
        Check(Hold(32, 811, 6, 25) is false && Hold(32, 811, 6.01f, 25) is true &&
            Hold(32, 811, 6, 26) is true && Hold(32, 811, 6, 1_500_000_000, uint.MaxValue) is true,
            "Walking Dead rescue includes exactly 25 percent at six seconds without integer overflow");
        Check(Hold(32, 811, 2.5f, 99) is false && Hold(32, 811, 2.51f, 99) is true &&
            Hold(32, 810, 2.5f, 1) is true && Hold(32, 3255, 5, 1) is true,
            "final rescue starts at 2.5 seconds regardless of HP and only affects Walking Dead");
        Write(settings, "WalkingDeadRescue", false);
        Check(Hold(32, 811, 2, 1) is true, "rescue can be disabled independently");
        Write(settings, "HolmgangHealTenths", int.MinValue);
        Write(settings, "SuperbolideHealTenths", int.MaxValue);
        Check(Hold(21, 409, 0.01f) is true && Hold(37, 1836, 10) is false && Hold(37, 1836, 10.01f) is true,
            "corrupt thresholds are clamped to zero and ten seconds");

        foreach (var c in cases) Write(settings, c.Field, c.Custom);
        settings = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(settings), type)!;
        Check(Read(settings, "TankHealTiming") is true && Read(settings, "WalkingDeadRescue") is false &&
            Read(settings, "ReserveTankInvulnerability") is true && Read(legacy, "TankHealTiming") is false &&
            cases.All(c => Equals(Read(settings, c.Field), c.Custom) && Equals(Read(legacy, c.Field), c.Default)),
            "five independent tenths and rescue survive copy and serialization without changing tank controls");
        foreach (var c in cases)
        {
            var t = c.Custom / 10f;
            Check(Hold(c.Job, c.Status, MathF.BitIncrement(t)) is true &&
                Hold(c.Job, c.Status, t) is false && Hold(c.Job, c.Status, MathF.BitDecrement(t)) is false,
                $"{c.Field} releases exactly at {t} seconds");
        }
        Write(settings, "TankHealTiming", false);
        Check(cases.All(c => Hold(c.Job, c.Status, 5, 1) == null),
            "disabling timing restores original decisions for every managed status");
        TestTankHitHistory();
    }

    private static void TestTankHitHistory()
    {
        var type = kit.GetType("LocalToolkit.TankHitHistory", true)!;
        var history = type.GetConstructor(B, [typeof(uint)])!.Invoke([42u]);
        T Static<T>(string name) where T : Delegate => type.GetMethod(name,
            BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<T>();
        T Bound<T>(string name) where T : Delegate => type.GetMethod(name, B)!.CreateDelegate<T>(history);
        var record = Bound<Action<uint, uint, uint, int, long>>("Record");
        var cast = Bound<Func<uint, uint, long, int>>("Cast");
        var swing = Bound<Func<uint, uint, long, int>>("Swing");
        var invuln = Static<Func<uint, uint>>("Invulnerability");
        var protectedByTank = Static<Func<uint, bool>>("Protected");
        var hp = Static<Func<uint, uint, int, long>>("EffectiveHp");
        var imminent = Static<Func<float, bool>>("Imminent");
        var buster = Static<Func<bool, bool, long, uint, long, long, long, int, bool>>("FirstBuster");
        bool Unknown(long effective, int threshold, uint max = 100, bool allow = true, bool measured = false,
            long seen = 900, long at = 1500) => buster(allow, measured, effective, max, 1000, seen, at, threshold);

        Check(invuln(19) == 30 && invuln(21) == 43 && invuln(32) == 3638 && invuln(37) == 16152 &&
            invuln(24) == 0 && invuln(0) == 0, "only the four tank jobs can request their own invulnerability");
        Check(new uint[] { 82, 409, 810, 811, 3255, 1836 }.All(protectedByTank) &&
            !protectedByTank(0) && !protectedByTank(43), "protect all invulnerability phases, not action IDs");
        Check(hp(30, 100, 5) == 35 && hp(30, 101, 1) == 32 && hp(30, 100, -1) == 30 &&
            hp(30, 100, 300) == 285 && hp(uint.MaxValue, uint.MaxValue, 100) == 2L * uint.MaxValue,
            "shield percent uses max HP, rounds up and cannot wrap");
        Check(imminent(0.1f) && imminent(1.4f) && !imminent(0.099f) && !imminent(1.401f) &&
            !imminent(float.NaN), "casts must be 100 to 1400 milliseconds away");

        record(1, 900, 11, 70000, 1000);
        Check(cast(1, 900, 1599) == 0 && cast(1, 900, 1600) == 70000 &&
            cast(1, 900, 301000) == 70000 && cast(1, 900, 301001) == 0,
            "one measured hit is reusable only on a later cast, for at most five minutes");
        Check(cast(2, 900, 2000) == 0 && cast(1, 901, 2000) == 0, "no sharing between attackers or actions");
        record(1, 900, 11, 99999, 2000);
        record(1, 900, 12, 99999, 999);
        record(2, 900, 11, 123, 2000);
        Check(cast(1, 900, 2600) == 70000 && cast(2, 900, 2600) == 123,
            "duplicate sequence and stale effects do not overwrite a hit or collide with another source");
        record(1, 900, 12, 30000, 3000);
        Check(cast(1, 900, 3600) == 30000, "last distinct damage replaces the prior sample without summing it");
        foreach (var source in new uint[] { 0, 42, 0xE0000000 })
        {
            record(source, 901, 1, 5000, 1000);
            Check(cast(source, 901, 2000) == 0, "ignore null, invalid and self damage sources");
        }
        record(1, 0, 1, 5000, 1000);
        record(1, 901, 2, 0, 1000);
        Check(cast(1, 0, 2000) == 0 && cast(1, 901, 2000) == 0, "missing action or damage cannot train predictions");

        foreach (var action in new uint[] { 7, 8, 900 })
        {
            record(3, action, 0, 100, 1000);
            record(3, action, 0, 110, 3000);
            Check(swing(3, action, 4000) == 0, "two hits cannot establish a basic attack rhythm");
            record(3, action, 0, 120, 5300);
            // 2000 and 2300 ms intervals average to 2150. Next expected swing is at 7450.
            var expected = action == 900 ? 0 : 120;
            Check(swing(3, action, 6249) == 0 && swing(3, action, 6250) == expected &&
                swing(3, action, 7350) == expected && swing(3, action, 7351) == 0 &&
                swing(3, action, 9450) == 0 && swing(4, action, 7000) == 0,
                $"only 7/8 use a stable rhythm for the next swing of that source ({action})");
            record(3, action, 0, 130, 7901);
            Check(swing(3, action, 9600) == 0, "over 300 ms rhythm drift invalidates the forecast");
        }

        var cfg = kit.GetType("LocalToolkit.Configuration", true)!;
        var saved = JsonConvert.DeserializeObject("""{"Version":18,"ReserveTankInvulnerability":true}""", cfg)!;
        const string thresholdKey = "UnknownTankbusterThreshold";
        Check(Read(saved, "LethalInvulnerability") is false && Read(saved, "UnknownTankbusterFallback") is false &&
            Read(saved, thresholdKey) is 35 && Read(Activator.CreateInstance(cfg)!, thresholdKey) is 35,
            "fresh and legacy settings keep the 35 percent default without enabling automatic invulnerability");
        Write(saved, "LethalInvulnerability", true);
        saved = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(saved), cfg)!;
        Check(Read(saved, "LethalInvulnerability") is true && Read(saved, "UnknownTankbusterFallback") is false &&
            !Unknown(1, 100, allow: false),
            "automatic protection alone never authorizes an unknown tankbuster");
        var legacy = JsonConvert.DeserializeObject(
            """{"Version":18,"LethalInvulnerability":true,"UnknownTankbusterFallback":true}""", cfg)!;
        Check(Read(legacy, "UnknownTankbusterFallback") is true && Read(legacy, thresholdKey) is 35 &&
            Unknown(hp(30, 100, 5), 35, seen: 750, at: 1100) && Unknown(35, 35, seen: 1000, at: 2400) &&
            !Unknown(hp(30, 100, 6), 35), "legacy opt-in retains the inclusive 35 percent effective HP threshold");
        var copy = cfg.GetMethod("Copy", B)!.Invoke(legacy, null)!;
        Write(copy, thresholdKey, 47);
        var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(copy), cfg)!;
        var threshold = (int)Read(loaded, thresholdKey)!;
        Check(threshold == 47 && Read(legacy, thresholdKey) is 35 && Read(loaded, "UnknownTankbusterFallback") is true &&
            Unknown(hp(80000, 200000, 7), threshold, 200000) && !Unknown(hp(80001, 200000, 7), threshold, 200000),
            "custom threshold survives copy and reload, including shield at the boundary and one HP above");
        Check(!Unknown(1, threshold, allow: false) && !Unknown(1, threshold, measured: true) &&
            !Unknown(1, 100, measured: true), "neither a custom threshold nor 100 percent overrides an existing sample");
        Check(Read(JsonConvert.DeserializeObject("""{"UnknownTankbusterThreshold":-1}""", cfg)!, thresholdKey) is 1 &&
            Read(JsonConvert.DeserializeObject("""{"UnknownTankbusterThreshold":101}""", cfg)!, thresholdKey) is 100,
            "out-of-range saved thresholds are normalized when the configuration is loaded");
        foreach (var minimum in new[] { 1, 0, int.MinValue })
            Check(Unknown(100, minimum, 10000) && !Unknown(101, minimum, 10000),
                "one percent is the inclusive lower limit for unmeasured tankbusters");
        foreach (var maximum in new[] { 100, 101, int.MaxValue })
            Check(Unknown(uint.MaxValue, maximum, uint.MaxValue) && !Unknown(hp(100, 100, 1), maximum),
                "100 percent is the upper limit even with a shield or an invalid stored threshold");
        Check(!Unknown(1, threshold, seen: 749) && !Unknown(1, threshold, seen: 1001) &&
            !Unknown(1, threshold, at: 1099) && !Unknown(1, threshold, at: 2401) &&
            !Unknown(0, threshold) && !Unknown(1, threshold, max: 0),
            "ignore stale or future hints, invalid HP and impacts outside the activation window");
    }
}
