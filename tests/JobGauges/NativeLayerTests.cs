#if TEST_NATIVE_LAYERS
using FFXIVClientStructs.FFXIV.Component.GUI;
using static LocalToolkit.JobGaugeOrder;
using static LocalToolkit.NativeUiLayers;
using Panel = LocalToolkit.QuickPanelOrder;

// Only managed test storage and stack data. Never call a game method.
internal static unsafe class NativeLayerTests
{
    internal static void Run(Action<bool, string> check)
    {
        var storage = new AtkUnitManager[1];
        var layers = storage[0].DepthLayers;
        check(layers.Length == 13 && layers[^1].Entries.Length == 256, "Native layer bounds match API 15");

        AtkUnitBase quick = default, gauge = default, next = default;
        quick.Id = 12;
        gauge.Id = 13;
        next.Id = 14;
        // Set the depth field only on these zeroed fixtures. DepthLayer's public setter
        // dispatches to a native virtual method that is not present outside the game.
        quick.Flags198 = gauge.Flags198 = next.Flags198 = 3u << 16;
        "QuickPanel\0"u8.CopyTo(quick.Name);
        "JobHudWAR0\0"u8.CopyTo(gauge.Name);
        "QuickPanelSetting\0"u8.CopyTo(next.Name);
        var panel = new Unit((nint)(&quick), quick.Id);
        ref var source = ref layers[3];
        source.Entries[0] = &gauge;
        source.Entries[1] = &quick;
        source.Entries[2] = &next;
        source.Count = 3;
        Span<Unit> buffer = stackalloc Unit[256];
        check(Panel.MatchesName(quick.Name) && !Panel.MatchesName(next.Name), "Client fixed-size native names");
        check(FindLayer(layers, quick.DepthLayer, panel, buffer, out var layer, out var index) &&
            layer == 3 && index == 1, "Panel identified by layer, address and ID");
        var original = Original(quick.DepthLayer, buffer[..source.Count], index);
        check(ReadLayer(ref source, 3, buffer, out var leading) && leading == 1,
            "Only leading job gauges count toward gauge placement");

        // Preserve the gauge restoration test independently of panel layer selection.
        source.Entries[1] = &next;
        source.Count = 2;
        gauge.Id++;
        check(ReadLayer(ref source, 3, buffer, out _) && original.PreviousId(buffer[..2]) == 0 &&
            original.NextId(buffer[..2]) == next.Id, "Only surviving restore neighbor can be referenced");

        next.Flags198 = 4u << 16;
        check(!ReadLayer(ref source, 3, buffer, out _), "Reject a transient depth mismatch");
        source.Entries[1] = default;
        check(!ReadLayer(ref source, 3, buffer, out _), "Reject a transient empty entry");
        source.Count = 257;
        check(!ReadLayer(ref source, 3, buffer, out _), "Reject invalid count before reading any entry");

        CheckPanelLayers(check, 0);
        CheckPanelLayers(check, 1);
    }

    private static void CheckPanelLayers(Action<bool, string> check, int firstDepth)
    {
        var storage = new AtkUnitManager[1];
        var layers = storage[0].DepthLayers;
        ref var normal = ref layers[4 - firstDepth];
        ref var raised = ref layers[5 - firstDepth];
        AtkUnitBase quick = default, chat = default, sibling = default;
        quick.Id = 21;
        chat.Id = 22;
        sibling.Id = 23;
        quick.Flags198 = chat.Flags198 = 4u << 16;
        sibling.Flags198 = 5u << 16;
        "QuickPanel\0"u8.CopyTo(quick.Name);
        "ChatLog\0"u8.CopyTo(chat.Name);
        var panel = new Unit((nint)(&quick), quick.Id);
        normal.Entries[0] = &chat;
        normal.Entries[1] = &quick;
        normal.Count = 2;

        var label = $" (base {firstDepth})";
        check(CanChangeLayer(layers, panel, 4, 5), "Panel can enter vacant layer 5" + label);
        check(!CanChangeLayer(layers, new Unit(0, panel.Id), 4, 5) &&
            !CanChangeLayer(layers, new Unit(panel.Address, 0), 4, 5), "Reject null addresses or missing IDs" + label);
        check(!CanChangeLayer(layers, panel, 4, 4) && !CanChangeLayer(layers, panel, 4, 12) &&
            !CanChangeLayer(layers, panel, 4, 3), "No same-layer, system-layer or lower-layer requests" + label);
        check(!CanChangeLayer(layers, panel, 5, 4), "No restore before a successful raise" + label);
        check(!CanChangeLayer(layers[..(5 - firstDepth)], panel, 4, 5), "Destination index unavailable" + label);
        check(!CanChangeLayer(layers, new Unit(panel.Address, chat.Id), 4, 5),
            "Matching address with another ID is insufficient" + label);
        check(!CanChangeLayer(layers, new Unit((nint)(&chat), panel.Id), 4, 5),
            "Matching ID with another address is insufficient" + label);
        quick.Flags198 = 3u << 16;
        check(!CanChangeLayer(layers, panel, 4, 5), "Panel depth does not match the source list" + label);
        quick.Flags198 = 4u << 16;
        normal.Count = 1;
        check(!CanChangeLayer(layers, panel, 4, 5), "Stale source entry outside count is ignored" + label);
        normal.Count = 257;
        check(!CanChangeLayer(layers, panel, 4, 5), "Invalid source count" + label);
        normal.Count = 2;
        normal.Entries[0] = &quick;
        check(!CanChangeLayer(layers, panel, 4, 5), "Ambiguous duplicate in source" + label);
        normal.Entries[0] = &chat;
        raised.Count = 1;
        check(!CanChangeLayer(layers, panel, 4, 5), "Incomplete destination entry" + label);
        raised.Entries[0] = &quick;
        check(!CanChangeLayer(layers, panel, 4, 5), "Panel present in both lists" + label);
        raised.Entries[0] = &sibling;
        check(CanChangeLayer(layers, panel, 4, 5), "Destination may contain another unit" + label);
        raised.Count = 256;
        check(!CanChangeLayer(layers, panel, 4, 5), "Destination at capacity" + label);
        raised.Count = 257;
        check(!CanChangeLayer(layers, panel, 4, 5), "Invalid destination count" + label);

        normal.Count = 1;
        raised.Entries[1] = &quick;
        raised.Count = 2;
        quick.Flags198 = 5u << 16;
        check(CanChangeLayer(layers, panel, 5, 4), "A verified panel may return to layer 4" + label);
        check(!CanChangeLayer(layers, panel, 5, 6) && !CanChangeLayer(layers, panel, 4, 5),
            "No second layer raise" + label);
        normal.Count = 2;
        check(!CanChangeLayer(layers, panel, 5, 4), "Skip restore if panel also appears at depth 4" + label);
        normal.Count = 256;
        check(!CanChangeLayer(layers, panel, 5, 4), "No space for a restore" + label);
    }
}
#endif
