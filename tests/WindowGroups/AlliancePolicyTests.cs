using System.Reflection;

internal static unsafe partial class Program
{
    static void TestAlliancePolicy()
    {
        var policy = kit.GetType("LocalToolkit.AllianceSupportPolicy", true)!;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        T Bind<T>(string name) where T : Delegate => policy.GetMethod(name, statics)!.CreateDelegate<T>();
        var choose = policy.GetMethod("Choose", statics)!;
        string Pick(bool lethal, bool urgent, bool raise, bool cleanse, bool heal) =>
            choose.Invoke(null, [lethal, urgent, raise, cleanse, heal])!.ToString()!;
        Check(Pick(true, true, true, true, true) == "LethalCleanse" &&
            Pick(true, false, false, false, false) == "LethalCleanse", "lethal dispel first even at full HP");
        Check(Pick(false, true, true, true, true) == "UrgentHeal", "urgent heal before raise");
        Check(Pick(false, false, true, true, true) == "Raise" && Pick(false, true, true, true, false) == "Raise",
            "raise before regular dispel and skip an unavailable urgent heal");
        Check(Pick(false, false, false, true, true) == "Cleanse" &&
            Pick(false, false, false, false, true) == "Heal" &&
            Pick(false, true, false, false, false) == "None", "regular dispel, top-up, or release rotation");
        var emergency = Bind<Func<uint, uint, bool>>("IsEmergency");
        Check(emergency(500, 1000) && !emergency(501, 1000) && !emergency(0, 0) &&
            !emergency(uint.MaxValue, uint.MaxValue), "emergency boundary and safe HP comparisons");

        var dispel = Bind<Func<uint, bool, int, float, int>>("CleansePriority");
        foreach (var id in new uint[] { 700, 910, 2965, 3364, 4558, 4594, 5184, 5185 })
            Check(dispel(id, true, 2, 3f) == 2 && dispel(id, false, 2, 3f) == 0,
                $"lethal debuff {id} must actually allow cleansing");
        Check(dispel(1769, false, 2, 30f) == 0 && dispel(5473, false, 2, 30f) == 0 &&
            dispel(910, true, 1, 3f) == 0, "ignore heal-to-full Doom and beneficial statuses");
        Check(dispel(17, true, 2, 3f) == 1 && dispel(17, true, 2, 0f) == 1 &&
            dispel(17, true, 2, 0.1f) == 0, "ordinary, untimed, and expiring debuffs");

        var raise = Bind<Func<uint, double, bool, bool, bool, bool, bool, bool, bool>>("CanRaise");
        bool Permit(uint mp = 6400, double dead = 2, bool pending = false, bool busy = false,
            bool swift = false, bool ready = true, bool require = true, bool moving = false) =>
            raise(mp, dead, pending, busy, swift, ready, require, moving);
        Check(Permit() && !Permit(mp: 6399) && !Permit(dead: 1.99), "reserve 4000 MP and wait for a stable death");
        Check(!Permit(pending: true) && !Permit(busy: true), "do not race an existing raise or another caster");
        Check(Permit(swift: true, ready: false, moving: true) && !Permit(ready: false),
            "a Swiftcast requirement allows an existing buff and rejects unavailable Swiftcast");
        Check(Permit(ready: false, require: false) && !Permit(ready: false, require: false, moving: true),
            "hard-cast raises require permission and standing still");
        var prepare = Bind<Func<bool, bool, bool, int, bool>>("CanPrepareSwiftcast");
        Check(prepare(false, true, false, 18) && !prepare(false, false, false, 90) &&
            !prepare(false, true, true, 90) && !prepare(false, true, false, 17),
            "optional automatic Swiftcast still needs a permitted raise, learned skill and no active buff");
        var reserved = prepare(true, true, false, 100);
        Check(!reserved && Permit(ready: reserved, require: false) && !Permit(ready: reserved, require: false, moving: true) &&
            !Permit(ready: reserved, require: true) && Permit(swift: true, ready: reserved, moving: true),
            "reserve Swiftcast without losing stationary raises, existing procs or movement and instant-only restrictions");
        var forbid = Bind<Func<uint, bool>>("NoRaise");
        Check(new uint[] { 148, 1140, 418, 1755, 2449, 3380, 4263 }.All(forbid) &&
            !forbid(43) && !forbid(44), "pending raise, revival protection and restrictions differ from weakness");
        var order = Bind<Func<uint, int>>("RaiseOrder");
        Check(order(24) == order(28) && order(33) == order(40) && order(40) < order(21) &&
            order(21) < order(35) && order(27) < order(20), "raise healers, tanks, other raisers, then damage jobs");

        var offer = Bind<Func<uint, int, int, bool, bool, bool, bool>>("OfferHeal");
        foreach (var id in new uint[] { 16531, 189, 24296 })
            Check(!offer(id, 5, 1, false, false, true) && offer(id, 45, 2, false, false, false) &&
                !offer(id, 85, 2, false, false, false) && offer(id, 85, 3, false, false, false),
                $"reserve the last job resource and use surplus {id}");
        foreach (var id in new uint[] { 3570, 3614 })
            Check(offer(id, 30, 1, false, false, false) && !offer(id, 31, 1, false, false, false) &&
                offer(id, 50, 2, false, false, false), $"emergency use of the final direct heal charge {id}");
        Check(offer(140, 15, 0, false, false, false) && !offer(140, 16, 0, false, false, false),
            "reserve Benediction for critical allies");
        foreach (var id in new uint[] { 137, 3595 })
            Check(!offer(id, 75, 0, true, false, true) && offer(id, 75, 0, false, false, false) &&
                !offer(id, 25, 0, false, false, false), $"do not overwrite HoTs or delay a direct rescue {id}");
        foreach (var id in new uint[] { 185, 37015, 24291 })
            Check(offer(id, 60, 0, false, false, false) && !offer(id, 60, 0, false, true, false),
                $"avoid overwriting an existing shield with {id}");
        foreach (var id in new uint[] { 120, 135, 190, 3594, 3610, 24284 })
            Check(offer(id, 45, 0, true, true, false) && !offer(id, 45, 0, false, false, true),
                $"basic healing {id} remains available while stationary");
        var support = Bind<Func<uint, bool>>("IsSupport");
        var heal = Bind<Func<uint, bool>>("IsHeal");
        var spells = Bind<Func<uint, int, uint[]>>("Spells");
        var all = new uint[] { 24, 28, 33, 40 }.SelectMany(job => spells(job, 100)).ToHashSet();
        Check(all.Count == 22 && all.All(support) && all.Count(heal) == 17 &&
            !heal(7568) && !heal(125) && !support(7571) && !support(7561) && !support(24290),
            "classify alliance support separately from movement, setup and healing");
        Check(new uint[] { 297, 1918, 2607, 2608, 2609 }.All(Bind<Func<uint, bool>>("IsShield")) &&
            new uint[] { 158, 835 }.All(Bind<Func<uint, bool>>("IsRegen")), "shield and regeneration status families");

        var confirms = Bind<Func<uint, byte, ushort, bool>>("Confirms");
        Check(confirms(7568, 16, 910) && confirms(7568, 17, 17) && !confirms(7568, 4, 1) &&
            !confirms(7568, 20, 910), "Esuna requires a target dispel, not a heal or no-effect event");
        foreach (var id in new uint[] { 125, 173, 3603, 24287 })
            Check(confirms(id, 14, 148) && confirms(id, 14, 1140) && !confirms(id, 15, 148) &&
                !confirms(id, 14, 418) && !confirms(id, 4, 10), $"raise {id} requires recipient raise status");
        Check(confirms(137, 14, 158) && !confirms(137, 4, 123) && !confirms(137, 14, 835) &&
            confirms(3595, 14, 835) && confirms(3595, 4, 123), "Regen and Aspected Benefic effect forms");
        Check(confirms(185, 14, 297) && confirms(37015, 4, 100) && confirms(24291, 14, 2607) &&
            !confirms(185, 14, 158) && !confirms(24291, 15, 2607), "target barriers and direct heal effects");
        Check(confirms(135, 4, 123) && !confirms(135, 20, 123) && !confirms(7571, 4, 123),
            "a plain heal needs a healing effect from a supported spell");

        var type = kit.GetType("LocalToolkit.AllianceHealReceipts", true)!;
        var log = Activator.CreateInstance(type, nonPublic: true)!;
        var submit = type.GetMethod("Submit", B)!.CreateDelegate<Action<long, uint, uint, uint, uint>>(log);
        var receive = type.GetMethod("Receive", B)!.CreateDelegate<Func<long, uint, uint, uint, uint, bool>>(log);
        var follow = type.GetMethod("ContinueHealing", B)!.CreateDelegate<Func<long, uint, uint, bool, bool>>(log);
        int Count(string key) => (int)Read(log, key)!;
        submit(1000, 1, 135, 20, 7);
        submit(1100, 1, 7568, 21, 8);
        submit(1200, 1, 125, 22, 9);
        Check(Count("Submitted") == 1 && Count("CleanseSubmitted") == 1 && Count("RaiseSubmitted") == 1 &&
            Count("Confirmed") == 0 && Count("CleanseConfirmed") == 0 && Count("RaiseConfirmed") == 0,
            "requests split into three categories before any reply");
        Check(!receive(1300, 1, 7568, 22, 8) && receive(1400, 1, 7568, 21, 8) && !receive(1410, 1, 7568, 21, 8) &&
            Count("CleanseConfirmed") == 1 && Count("Confirmed") == 0 && Count("RaiseConfirmed") == 0,
            "a matching Esuna increments only the cleanse counter once");
        Check(receive(1500, 1, 125, 22, 9) && Count("RaiseConfirmed") == 1 && Count("Confirmed") == 0,
            "raise confirmation is separate from healing");
        Check(receive(1600, 1, 135, 20, 7) && Count("Confirmed") == 1 && Count("CleanseConfirmed") == 1 &&
            Count("RaiseConfirmed") == 1, "received heal keeps existing utility totals");
        Check(follow(1700, 1, 20, true) && !follow(1700, 1, 21, true) && !follow(1700, 1, 22, true),
            "only an actual heal enables follow-up healing");
        submit(2000, 1, 173, 22, 10);
        submit(2100, 1, 7568, 21, 11);
        Check(!receive(7101, 1, 7568, 21, 11) && receive(10000, 1, 173, 22, 10),
            "an eight-second raise does not extend the five-second timeout of a later Esuna");
        submit(11000, 1, 3603, 23, 12);
        submit(12000, 1, 24287, 24, 13);
        Check(receive(23000, 1, 3603, 23, 12) && !receive(24001, 1, 24287, 24, 13) &&
            Count("RaiseSubmitted") == 4 && Count("RaiseConfirmed") == 3 &&
            Count("CleanseSubmitted") == 2 && Count("CleanseConfirmed") == 1,
            "twelve-second raise deadline and independent timeouts for utility effects");
    }
}
