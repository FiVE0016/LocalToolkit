using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using static FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;

internal static unsafe class HotbarIconTests
{
    private delegate void Apply(RaptureHotbarModule* module, bool enabled, long now);
    private delegate void Render(RaptureHotbarModule* module, HotbarSlot* slot, HotbarUIIntermediate* output, long now);
    private delegate bool HasButton(RaptureHotbarModule* module);

    // Exercise the release DLL against a blank API 15 module. Never call
    // Instance(), look up an actual hotbar or execute an action.
    internal static void Run(Assembly kit, Action<bool, string> check)
    {
        var type = kit.GetType("LocalToolkit.PvpHotbarIcon", true)!;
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

            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var renderer = Activator.CreateInstance(type, true);
            var pin = type.GetField("fixedIcon", instance)!;
            pin.SetValue(renderer, 9630u);
            var draw = type.GetMethod("FilterRender", instance)!.CreateDelegate<Render>(renderer);
            var has = type.GetMethod("HasButton", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<HasButton>();
            check(!has(module), "never fall back on PvE hotbars");
            module->PvPHotbarsActive = true;
            check(has(module), "recognize a loaded PvP ST slot");
            slot.IsLoaded = cross.IsLoaded = false;
            check(!has(module), "unloaded and AoE slots do not trigger fallback");
            slot.IsLoaded = cross.IsLoaded = true;
            // These references point into the unmanaged block allocated above.
            var normalPtr = (HotbarSlot*)Unsafe.AsPointer(ref slot);
            var crossPtr = (HotbarSlot*)Unsafe.AsPointer(ref cross);
            var otherPtr = (HotbarSlot*)Unsafe.AsPointer(ref other);
            var data = new HotbarUIIntermediate { ActionId = 29402, IconId = 9630, CooldownSeconds = 8,
                CurrentChargeCount = 2, ActionAvailable1 = true, DrawAnts = true };
            slot.ApparentActionId = 29402;
            draw(module, normalPtr, &data, 1000);
            cross.ApparentActionId = 43251;
            data.ActionId = 43251;
            data.IconId = 9086;
            before = memory.ToArray();
            var expected = data;
            expected.IconId = 9630;
            draw(module, crossPtr, &data, 1030);
            check(memory.SequenceEqual(before) && new Span<byte>(&data, sizeof(HotbarUIIntermediate))
                .SequenceEqual(new Span<byte>(&expected, sizeof(HotbarUIIntermediate))),
                "normal/cross copies share only the render icon, preserving hotbar, action, costs and cooldowns");
            data.IconId = 9010;
            draw(module, otherPtr, &data, 1040);
            check(data.IconId == 9010, "AoE untouched during rendering");
            slot.CommandId = 29402;
            draw(module, normalPtr, &data, 1050);
            check(data.IconId == 9010, "native skill key untouched");
            slot.CommandId = 1_000_000;
            slot.CommandType = HotbarSlotType.Macro;
            draw(module, normalPtr, &data, 1060);
            check(data.IconId == 9010, "macro untouched");
            slot.CommandType = HotbarSlotType.Action;
            data.IconId = 9086;
            draw(module, crossPtr, &data, 1279);
            check(data.IconId == 9630, "non-ST draws cannot reset the ST timer");
            data.IconId = 9086;
            draw(module, crossPtr, &data, 1280);
            check(data.IconId == 9630, "longer role suggestions stay pinned");
            data.IconId = 9131;
            module->PvPHotbarsActive = false;
            draw(module, normalPtr, &data, 1300);
            check(data.IconId == 9131, "PvE render untouched");
            module->PvPHotbarsActive = true;
            type.GetMethod("Clear", instance)!.Invoke(renderer, null);
            check((uint)pin.GetValue(renderer)! == 0, "clear drops the old pinned image");
            pin.SetValue(renderer, 9131u);
            slot.ApparentActionId = 29074;
            draw(module, normalPtr, &data, 1320);
            check(data.IconId == 9131, "first WAR frame is fresh after job change");
            data.IconId = 9248;
            pin.SetValue(renderer, 9248u);
            slot.ApparentActionId = 29664;
            draw(module, normalPtr, &data, 2500);
            check(data.IconId == 9248, "fresh SMN frame after the bar is hidden");
            draw(null, null, null, 2520);

            var cache = new Dictionary<uint, uint> { [1_000_000] = 29402 };
            type.GetField("wrathButtons", instance)!.SetValue(renderer, cache);
            type.GetField("job", instance)!.SetValue(renderer, 31u);
            pin.SetValue(renderer, 9630u);
            int Stat(string name) => (int)type.GetField(name, instance)!.GetValue(renderer)!;
            data.IconId = 3001;
            slot.ApparentActionId = data.ActionId = 29402;
            draw(module, normalPtr, &data, 2540);
            check(Stat("splitImage") == 1 && Stat("splitCache") == 0 && Stat("splitApparent") == 0 &&
                Stat("splitOutput") == 0 && cache[1_000_000] == 29402, "a Split Shot icon alone is not a PvE action");
            data.IconId = 3001;
            cache[1_000_000] = slot.ApparentActionId = 2866;
            draw(module, normalPtr, &data, 2560);
            check(Stat("splitImage") == 2 && Stat("splitCache") == 1 && Stat("splitApparent") == 1 &&
                Stat("splitOutput") == 0 && data.IconId == 9630 && data.ActionId == 29402 && cache[1_000_000] == 2866,
                "cache, apparent action and render action are measured separately without writing the cache");
            slot.ApparentActionId = 29664;

            var fallback = Activator.CreateInstance(type, true);
            type.GetField("sealRock", instance)!.SetValue(fallback, true);
            pin.SetValue(fallback, 9248u);
            var scan = type.GetMethod("Apply", instance)!.CreateDelegate<Apply>(fallback);
            slot.IconId = 9248;
            var crossOriginal = cross.IconId;
            scan(module, true, 3000);
            check(cross.IconId == 9248, "cross fallback pins the initial role skill too");
            slot.ApparentActionId = 29665;
            slot.IconId = 9249;
            cross.IconId = crossOriginal; // fresh game draw before the second scan
            before = memory.ToArray();
            scan(module, true, 3040);
            check(slot.IconId == 9248, "Seal Rock fallback covers non-MCH jobs");
            scan(module, false, 3060);
            check(memory.SequenceEqual(before), "fallback fully reversible without a repaint");
        }
        finally { NativeMemory.Free(module); }
    }
}
