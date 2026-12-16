using FFXIVClientStructs.FFXIV.Client.Game;
using Gearset = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule;

namespace LocalToolkit;

// IDs include the HQ offset. Materia grades in empty sockets and unused fields of empty slots
// can contain old data. Compare only the values that belong to an equipped item.
internal readonly record struct GearDetails(uint Id, uint Glamour, byte Dye1, byte Dye2,
    int Socket0, int Socket1, int Socket2, int Socket3, int Socket4)
{
    private static int Socket(ushort materia, byte grade) => materia == 0 ? 0 : materia | (grade << 16);

    internal static GearDetails Make(uint id, uint glamour, byte dye1, byte dye2, ReadOnlySpan<ushort> materia, ReadOnlySpan<byte> grades)
        => id == 0 ? default : new(id, glamour, dye1, dye2, Socket(materia[0], grades[0]),
            Socket(materia[1], grades[1]), Socket(materia[2], grades[2]), Socket(materia[3], grades[3]),
            Socket(materia[4], grades[4]));

    internal static unsafe GearDetails Worn(InventoryItem* item, uint id) =>
        Make(id, item->GlamourId, item->Stains[0], item->Stains[1], item->Materia, item->MateriaGrades);

    internal static GearDetails Registered(ref Gearset.GearsetItem item) =>
        Make(item.ItemId, item.GlamourId, item.Stain0Id, item.Stain1Id, item.Materia, item.MateriaGrades);

    internal GearMismatch Compare(GearDetails other)
    {
        var result = GearMismatch.None;
        if (Id != other.Id) result |= GearMismatch.Item;
        if (Glamour != other.Glamour) result |= GearMismatch.Glamour;
        if (Dye1 != other.Dye1 || Dye2 != other.Dye2) result |= GearMismatch.Dye;
        if (Socket0 != other.Socket0 || Socket1 != other.Socket1 || Socket2 != other.Socket2 ||
            Socket3 != other.Socket3 || Socket4 != other.Socket4) result |= GearMismatch.Materia;
        return result;
    }
}

[Flags]
internal enum GearMismatch
{
    None = 0, Item = 1, Glamour = 2, Dye = 4, Materia = 8, Glasses = 16, Display = 32, Button = 64,
}

internal static class AutoGearsetSync
{
    internal const long SettleMs = 500;
    internal const long VerifyMs = 650;

    // A switch can apply a plate or change the display options with no item-level upgrade.
    // A disabled button is conclusive for display flags, which can reflect a temporary pose.
    internal static GearMismatch Difference(GearMismatch gear, bool glasses, bool display, bool? button)
    {
        if (glasses) gear |= GearMismatch.Glasses;
        if (display && button != false) gear |= GearMismatch.Display;
        if (button == true) gear |= GearMismatch.Button;
        return gear;
    }

    internal static bool SlotConfirmed(int slot, uint[] saved, uint[] worn, int source)
    {
        if (saved[slot] == worn[slot] || source >= 0) return true;
        // An existing ring pair can be worn in the opposite order after a switch.
        return slot is 11 or 12 && saved[11] == worn[12] && saved[12] == worn[11];
    }

    internal static bool NeedsUpdate(int changes, GearMismatch differences) =>
        changes > 0 || differences != GearMismatch.None;

    internal static bool Confirmed(GearMismatch differences, bool? button) =>
        button != true && differences == GearMismatch.None;

    internal static bool CanRetry(int attempts, long elapsed, bool buttonEnabled) =>
        attempts == 1 && elapsed >= 1200 && buttonEnabled;
}
