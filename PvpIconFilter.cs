namespace LocalToolkit;

// The renderer provides a fresh icon. The legacy slot path can read back
// its own output and must recover the last unfiltered value first.
internal sealed class PvpIconFilter(int count)
{
    private const int DelayMs = 180;
    internal const uint SealRock = 431;
    internal static bool Enabled(uint zone, uint job, bool sealRock, bool machinist) =>
        zone == SealRock ? sealRock && PvpTargetPolicy.BasicAttack(job) != 0 &&
            (job != PvpMachinistPolicy.Job || machinist) :
            zone != 0 && job == PvpMachinistPolicy.Job && machinist;

    private struct Slot
    {
        internal uint Action, Original, Shown;
        internal long Since;
        internal int Delay;
    }

    private readonly Slot[] slots = new Slot[count];
    internal int Changes { get; private set; }
    internal int Suppressed { get; private set; }
    internal void Forget() => Array.Clear(slots);

    internal uint Update(int index, long now, bool enabled, uint command, bool actionTypes, uint action, uint icon,
        uint pin = 0, bool fresh = false)
    {
        if ((uint)index >= (uint)slots.Length) return icon;
        ref var slot = ref slots[index];
        if (command != PvpTargetPolicy.SingleTarget || !actionTypes ||
            pin == 0 && (icon is 0 or uint.MaxValue || action != 43251 && !PvpMachinistPolicy.PlayerSkill(action)))
        {
            slot = default;
            return icon;
        }

        // Some frames reuse the icon written on the previous frame. Never
        // mistake that value for a new recommendation, even during cleanup.
        if (!fresh && slot.Shown != 0 && slot.Action == action && icon == slot.Shown) icon = slot.Original;
        if (!enabled)
        {
            slot = default;
            return icon;
        }

        if (pin != 0)
        {
            // In Seal Rock even repeated pause or unresolved frames belong to
            // the same virtual command. Never restart a timer or change actions.
            if (slot.Shown != 0 && slot.Original != icon)
            {
                ++Changes;
                ++Suppressed;
            }
            slot = new() { Action = action, Original = icon, Shown = pin };
            return pin;
        }
        if (slot.Action == 0)
            slot = new() { Action = action, Original = icon, Shown = icon, Since = now };
        else if (slot.Original != icon)
        {
            ++Changes;
            if (slot.Original != slot.Shown) ++Suppressed;
            slot.Delay = DelayMs;
            slot.Original = icon;
            slot.Since = now;
        }
        slot.Action = action;
        if (now - slot.Since >= slot.Delay) slot.Shown = slot.Original;
        return slot.Shown;
    }
}
