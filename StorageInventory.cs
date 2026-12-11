using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel;
using CabinetRow = Lumina.Excel.Sheets.Cabinet;

namespace LocalToolkit;

internal static unsafe class StorageInventory
{
    internal const uint ItemVariantRange = 500_000;

    internal static HashSet<uint> CabinetItemIds(ExcelSheet<CabinetRow> sheet) =>
        sheet.Where(row => row.Item.RowId != 0).Select(row => row.Item.RowId).ToHashSet();

    internal static HashSet<uint> GetRegisteredGear(RaptureGearsetModule* gearsets)
    {
        var ids = new HashSet<uint>();
        foreach (ref var gearset in gearsets->Entries)
        {
            if ((gearset.Flags & RaptureGearsetModule.GearsetFlag.Exists) == 0)
                continue;
            foreach (var slot in gearset.Items)
                ids.Add(slot.ItemId % ItemVariantRange);
        }
        return ids;
    }

    internal static bool HasDyeOrMateria(InventoryItem* item)
    {
        foreach (var dye in item->Stains)
            if (dye != 0)
                return true;
        foreach (var materia in item->Materia)
            if (materia != 0)
                return true;
        return false;
    }
}
