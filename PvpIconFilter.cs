namespace LocalToolkit;

// Keep each copy of the button independent. Only the icon is delayed, never
// the action displayed by the client or the action invoked by a key press.
internal sealed class PvpIconFilter(int count)
{
    private const int DelayMs = 180;
    private struct Slot
    {
        internal uint Action, Original, Shown;
        internal long Since;
    }

    private readonly Slot[] slots = new Slot[count];
    internal int Changes { get; private set; }
    internal int Suppressed { get; private set; }
    internal void Forget() => Array.Clear(slots);

    internal uint Update(int index, long now, bool enabled, uint command, bool actionTypes, uint action, uint icon)
    {
        if ((uint)index >= (uint)slots.Length) return icon;
        ref var slot = ref slots[index];
        if (command != PvpTargetPolicy.SingleTarget || !actionTypes || icon is 0 or uint.MaxValue ||
            !PvpMachinistPolicy.PlayerSkill(action))
        {
            slot = default;
            return icon;
        }

        // Some frames reuse the icon written on the previous frame. Never
        // mistake that value for a new recommendation, even during cleanup.
        if (slot.Action == action && icon == slot.Shown) icon = slot.Original;
        if (!enabled)
        {
            slot = default;
            return icon;
        }

        if (slot.Action == 0)
            slot = new() { Action = action, Original = icon, Shown = icon, Since = now };
        else if (slot.Original != icon)
        {
            ++Changes;
            if (slot.Original != slot.Shown && now - slot.Since < DelayMs) ++Suppressed;
            slot.Original = icon;
            slot.Since = now;
        }
        slot.Action = action;
        if (now - slot.Since >= DelayMs) slot.Shown = slot.Original;
        return slot.Shown;
    }
}
