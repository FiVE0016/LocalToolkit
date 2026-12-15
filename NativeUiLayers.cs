using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static LocalToolkit.JobGaugeOrder;

namespace LocalToolkit;

/// <summary>Snapshots contain identities only. Resolve a live addon again before every restore.</summary>
internal static unsafe class NativeUiLayers
{
    internal sealed record Move(string Name, Unit Target, Place OriginalPlace, int OriginalLayerIndex, uint DestinationDepth);

    // Check only the two ordinary layers involved. Never follow a cached pointer or
    // use an unrelated unit as a reference for raising or restoring the panel.
    internal static bool CanChangeLayer(Span<AtkUnitList> layers, Unit panel, uint depth, uint target)
    {
        if (panel.Id == 0 || panel.Address == 0 ||
            (depth, target) is not ((QuickPanelOrder.Normal, QuickPanelOrder.Raised) or
                (QuickPanelOrder.Raised, QuickPanelOrder.Normal))) return false;
        var found = false;
        for (var offset = 0; offset <= 1; ++offset)
        {
            var src = (int)depth - offset;
            var dst = (int)target - offset;
            if (src >= layers.Length || dst >= layers.Length) continue;
            ref var source = ref layers[src];
            ref var destination = ref layers[dst];
            if (source.Count > source.Entries.Length || destination.Count > destination.Entries.Length) return false;
            for (var i = 0; i < source.Count; ++i)
            {
                var live = source.Entries[i].Value;
                if ((nint)live != panel.Address) continue;
                if (found || live->Id != panel.Id || live->DepthLayer != depth ||
                    destination.Count == destination.Entries.Length) return false;
                for (var j = 0; j < destination.Count; ++j)
                    if (destination.Entries[j].Value == null || destination.Entries[j].Value == live) return false;
                found = true;
            }
        }
        return found;
    }

    internal static bool FindLayer(Span<AtkUnitList> layers, uint depth, Unit target, Span<Unit> buffer,
        out int layerIndex, out int index)
    {
        index = -1;
        for (layerIndex = 0; layerIndex < layers.Length; layerIndex++)
        {
            if (!TryBackLayer(layerIndex, depth, out _) ||
                !ReadLayer(ref layers[layerIndex], depth, buffer, out _)) continue;
            index = buffer[..layers[layerIndex].Count].IndexOf(target);
            if (index >= 0) return true;
        }
        return false;
    }

    internal static bool ReadLayer(ref AtkUnitList layer, uint depth, Span<Unit> buffer, out int leadingGauges)
    {
        leadingGauges = 0;
        if (layer.Count > layer.Entries.Length || layer.Count > buffer.Length) return false;
        var entries = layer.Entries;
        for (var i = 0; i < layer.Count; i++)
        {
            var unit = entries[i].Value;
            if (unit == null || unit->Id == 0 || unit->DepthLayer != depth) return false;
            buffer[i] = new((nint)unit, unit->Id);
            if (i == leadingGauges && unit->Name.StartsWith("JobHud"u8)) leadingGauges++;
        }
        return true;
    }

    internal static bool RestoreOne(IGameGui gameGui, RaptureAtkUnitManager* manager, Move move)
    {
        var current = gameGui.GetAddonByName(move.Name);
        if (current.IsNull || !current.IsReady || current.Name != move.Name ||
            new Unit(current.Address, current.Id) != move.Target) return true;
        var addon = (AtkUnitBase*)current.Address;
        if (addon->DepthLayer != move.DestinationDepth) return true;

        var layers = manager->DepthLayers;
        var index = move.OriginalLayerIndex;
        var prior = move.OriginalPlace;
        Span<Unit> buffer = stackalloc Unit[256];
        if ((uint)index >= layers.Length ||
            !FindLayer(layers, move.DestinationDepth, move.Target, buffer, out var from, out _) ||
            !ReadLayer(ref layers[index], prior.Layer, buffer, out _) ||
            (from != index && layers[index].Count == buffer.Length)) return false;

        var layer = buffer[..layers[index].Count];
        return manager->SetAddonDepthLayerAndOrder(addon, prior.Layer, prior.PreviousId(layer), prior.NextId(layer));
    }
}
