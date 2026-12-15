using System.Reflection;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using static FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;

internal static unsafe class HotbarIconTests
{
    private delegate void Apply(RaptureHotbarModule* module, bool enabled, long now);

    // Exercise the release DLL against a blank API 15 module. Never call
    // Instance(), look up an actual hotbar or execute an action.
    internal static void Run(Assembly kit, Action<bool, string> check)
    {
        var type = kit.GetType("LocalToolkit.PvpMachinistIcon", true)!;
        var apply = type.GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Apply>(Activator.CreateInstance(type, true));
        var module = (RaptureHotbarModule*)NativeMemory.AllocZeroed((nuint)sizeof(RaptureHotbarModule));
        try
        {
            check(module->Hotbars.Length == 18 && module->Hotbars[0].Slots.Length == 16, "API 15 hotbar layout");
            module->ModuleReady = module->PvPHotbarsActive = true;
            ref var slot = ref module->Hotbars[0].Slots[0];
            ref var cross = ref module->Hotbars[17].Slots[15];
            ref var other = ref module->Hotbars[1].Slots[5];
            slot.IsLoaded = true;
            slot.CommandType = slot.ApparentSlotType = HotbarSlotType.Action;
            slot.CommandId = 1_000_000;
            slot.ApparentActionId = 29402;
            slot.IconId = 12;
            cross = other = slot;
            other.CommandId = 1_000_001;
            apply(module, true, 0);
            slot.ApparentActionId = cross.ApparentActionId = other.ApparentActionId = 29405;
            slot.IconId = cross.IconId = other.IconId = 16;
            var memory = new Span<byte>(module, sizeof(RaptureHotbarModule));
            var before = memory.ToArray();
            apply(module, true, 25);
            check(slot.IconId == 12 && cross.IconId == 12 && other.IconId == 16, "two ST slots filtered, AoE untouched");
            apply(module, false, 40);
            check(memory.SequenceEqual(before), "full module restored byte for byte on disable");
            apply(module, true, 70);
            slot.ApparentActionId = 29402;
            slot.IconId = 12;
            apply(module, true, 80);
            check(slot.IconId == 16 && slot.CommandId == 1_000_000 && slot.ApparentActionId == 29402,
                "icon hold never replaces the command or the apparent action");
            apply(module, true, 260);
            check(slot.IconId == 12, "release stable icon even if native game does not reload it");
            module->PvPHotbarsActive = false;
            slot.ApparentActionId = 29405;
            slot.IconId = 16;
            apply(module, true, 270);
            check(slot.IconId == 16, "normal hotbars excluded");
            apply(null, true, 280);
        }
        finally { NativeMemory.Free(module); }
    }
}
