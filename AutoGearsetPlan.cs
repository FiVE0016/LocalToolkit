using FFXIVClientStructs.FFXIV.Client.Game;

namespace LocalToolkit;

// Inventory and gearset slots share the same order. Always keep the job stone and the retired waist slot.
internal sealed class AutoGearsetPlan
{
    internal const int Count = 14;
    internal const uint Hq = 1_000_000;
    internal readonly uint[] Expected;
    internal readonly uint[] Target;
    internal readonly int[] Sources = new int[Count];
    private readonly uint[] scores = new uint[Count];

    internal AutoGearsetPlan(uint[] equipped, uint[] levels)
    {
        Expected = (uint[])equipped.Clone();
        Target = (uint[])equipped.Clone();
        Array.Fill(Sources, -1);
        for (var i = 0; i < Count; i++) scores[i] = Score(equipped[i], levels[i]);
    }

    internal static InventoryType Chest(int slot) => slot switch
    {
        0 => InventoryType.ArmoryMainHand, 1 => InventoryType.ArmoryOffHand,
        2 => InventoryType.ArmoryHead, 3 => InventoryType.ArmoryBody, 4 => InventoryType.ArmoryHands,
        6 => InventoryType.ArmoryLegs, 7 => InventoryType.ArmoryFeets, 8 => InventoryType.ArmoryEar,
        9 => InventoryType.ArmoryNeck, 10 => InventoryType.ArmoryWrist,
        11 or 12 => InventoryType.ArmoryRings, _ => default,
    };

    private static uint Score(uint id, uint level) => id == 0 ? 0 : 1 + 2 * level + (id >= Hq ? 1u : 0);

    internal bool Consider(int slot, uint chest, int source, uint id, uint level, bool unique)
    {
        if (id == 0 || source < 0 || chest == 0 || chest != (uint)Chest(slot)) return false;
        if (slot is 11 or 12)
        {
            // Ring order can differ between the recommendation and equipped slots.
            if (Sources[11] == source || Sources[12] == source) return false;
            if (unique && (Target[11] % Hq == id % Hq || Target[12] % Hq == id % Hq)) return false;
            slot = scores[11] <= scores[12] ? 11 : 12;
        }
        var score = Score(id, level);
        if (score <= scores[slot]) return false;
        Target[slot] = id;
        Sources[slot] = source;
        scores[slot] = score;
        return true;
    }

    // Return the first slot still to equip. -1 means complete, -2 means a manual edit / stale plan.
    internal int Next(uint[] actual, uint[] registered)
    {
        var next = -1;
        for (var i = 0; i < Count; i++)
        {
            if (actual[i] != Expected[i] || Target[i] == 0 && registered[i] != 0) return -2;
            if (actual[i] != Target[i] && next < 0) next = i;
        }
        return next;
    }
}
