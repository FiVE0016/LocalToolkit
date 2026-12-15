using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using static FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;

namespace LocalToolkit;

internal sealed unsafe class PvpMachinistIcon
{
    // API 15 has 10 normal and 8 cross hotbars, with 16 live slots each.
    private readonly PvpIconFilter filter = new(18 * 16);
    private bool tracking;
    internal int Changes => filter.Changes;
    internal int Suppressed => filter.Suppressed;
    internal bool Found { get; private set; }

    internal void Clear()
    {
        try { Update(false, 0); }
        finally
        {
            filter.Forget();
            Found = false;
            tracking = false;
        }
    }

    internal void Update(bool enabled, long now)
    {
        if (!enabled && !tracking) return;
        Apply(RaptureHotbarModule.Instance(), enabled, now);
    }

    // A live pointer is valid for this framework update only.
    private void Apply(RaptureHotbarModule* module, bool enabled, long now)
    {
        Found = false;
        if (module == null || !module->ModuleReady)
        {
            if (tracking) filter.Forget();
            tracking = false;
            return;
        }

        enabled &= module->PvPHotbarsActive;
        if (!enabled && !tracking) return;
        var index = 0;
        foreach (ref var bar in module->Hotbars)
        foreach (ref var slot in bar.Slots)
        {
            var actions = slot.CommandType == HotbarSlotType.Action && slot.ApparentSlotType == HotbarSlotType.Action;
            if (enabled && actions && slot.IsLoaded && slot.CommandId == PvpTargetPolicy.SingleTarget &&
                PvpMachinistPolicy.PlayerSkill(slot.ApparentActionId)) Found = true;
            var icon = filter.Update(index++, now, enabled && slot.IsLoaded, slot.CommandId, actions,
                slot.ApparentActionId, slot.IconId);
            if (icon != slot.IconId) slot.IconId = icon;
        }
        tracking = enabled;
    }
}
