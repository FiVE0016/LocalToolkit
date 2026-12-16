using System.Reflection;

internal static unsafe partial class Program
{
    private delegate T ReadGearDetails<T>(uint id, uint glamour, byte stain0, byte stain1,
        ReadOnlySpan<ushort> materia, ReadOnlySpan<byte> grades);

    private static void TestGearsetSync()
    {
        var details = kit.GetType("LocalToolkit.GearDetails", true)!;
        typeof(Program).GetMethod(nameof(TestGearFields), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(details).Invoke(null, null);
        var sync = kit.GetType("LocalToolkit.AutoGearsetSync", true)!;
        var flags = kit.GetType("LocalToolkit.GearMismatch", true)!;
        object Diff(string value) => Enum.Parse(flags, value);
        object Call(string name, params object?[] values) =>
            sync.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, values)!;
        bool Needs(int changes, string mismatch) => (bool)Call("NeedsUpdate", changes, Diff(mismatch));
        bool Confirmed(string mismatch, bool? enabled) => (bool)Call("Confirmed", Diff(mismatch), enabled);

        uint[] saved = new uint[14], worn = new uint[14];
        saved[11] = worn[12] = 118;
        saved[12] = worn[11] = 119;
        Check((bool)Call("SlotConfirmed", 11, saved, worn, -1) && (bool)Call("SlotConfirmed", 12, saved, worn, -1),
            "swapped ring pair is safe to register");
        worn[11] = 132;
        Check(!(bool)Call("SlotConfirmed", 11, saved, worn, -1) && (bool)Call("SlotConfirmed", 11, saved, worn, 0),
            "unplanned replacements cannot overwrite a missing piece");
        Check(!Confirmed("Display", null), "unreadable button cannot confirm transient display differences");
        Check(!Needs(0, "None") && Needs(2, "None"), "clean switch versus two upgraded pieces");
        foreach (var reason in new[] { "Button", "Glamour", "Dye", "Materia", "Glasses", "Item" })
        {
            Check(Needs(0, reason), $"no gear upgrade but {reason} still requires a sync");
            Check(!Confirmed(reason, null), $"an unchecked button cannot hide a {reason} mismatch");
        }
        Check(!Confirmed("None", true), "enabled button vetoes ID-only success");
        Check(Confirmed("None", false) && Confirmed("None", null), "clean registration with disabled or closed panel");
        Check(!Confirmed("Dye", false), "button state alone cannot prove the outfit matches");
        Check(Call("Difference", Diff("None"), false, false, true).Equals(Diff("Button")), "button alone can request a save");
        Check(Call("Difference", Diff("None"), false, true, false).Equals(Diff("None")), "temporary visibility while disabled");
        Check(Call("Difference", Diff("None"), true, false, null).Equals(Diff("Glasses")), "closed panel preserves accessory check");
        Check(!(bool)Call("CanRetry", 1, 1199L, true) && (bool)Call("CanRetry", 1, 1200L, true) &&
            !(bool)Call("CanRetry", 1, 1200L, false) && !(bool)Call("CanRetry", 2, 8000L, true),
            "only one delayed retry of a persistently enabled button");
    }

    private static void TestGearFields<T>()
    {
        var read = typeof(T).GetMethod("Make", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<ReadGearDetails<T>>();
        var compare = typeof(T).GetMethod("Compare", B)!;
        var sockets = new ushort[5];
        var grades = new byte[5];
        T Piece(uint id = 100, uint glamour = 0, byte dye1 = 0, byte dye2 = 0) =>
            read(id, glamour, dye1, dye2, sockets, grades);
        string Difference(T left, T right) => compare.Invoke(left, [right])!.ToString()!;
        var plain = Piece();
        Check(Difference(plain, Piece(1_000_100)) == "Item", "HQ difference survives");
        Check(Difference(plain, Piece(glamour: 200)) == "Glamour", "same ID, different projection");
        Check(Difference(plain, Piece(dye1: 1)) == "Dye" && Difference(plain, Piece(dye2: 2)) == "Dye",
            "both dye channels are significant");
        for (var i = 0; i < 5; i++)
        {
            grades[i] = 1;
            Check(Difference(plain, Piece()) == "None", "unused grade ignored");
            sockets[i] = 10;
            var melded = Piece();
            Check(Difference(plain, melded) == "Materia", $"materia slot {i}");
            grades[i]++;
            Check(Difference(melded, Piece()) == "Materia", $"materia grade {i}");
            sockets[i] = 0;
        }
        Check(Difference(Piece(0), Piece(0, 200, 1, 2)) == "None", "empty slots ignore old attributes");
    }
}
