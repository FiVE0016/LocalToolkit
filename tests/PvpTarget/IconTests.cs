using LocalToolkit;
using static LocalToolkit.PvpMachinistPolicy;
using static LocalToolkit.PvpTargetPolicy;

internal static class IconTests
{
    internal static void Run(Action<bool, string> check)
    {
        var filter = new PvpIconFilter(2);
        uint Show(long now, uint action, uint icon, int slot = 0, bool on = true,
            uint button = SingleTarget, bool actions = true) =>
            filter.Update(slot, now, on, button, actions, action, icon);

        check(Show(0, Basic, 1) == 1 && Show(0, Drill, 2, 1) == 2, "each slot starts at its own icon");
        check(Show(20, Drill, 2) == 1 && Show(20, Wildfire, 3, 1) == 2, "hold a new icon per slot");
        check(Show(40, Drill, 1) == 1 && Show(60, Wildfire, 3) == 1 && Show(80, Basic, 1) == 1,
            "rapid recommendations and readback do not flicker");
        check(Show(199, Wildfire, 3, 1) == 2 && Show(200, Wildfire, 2, 1) == 3,
            "stable recommendation wins after 180 ms even without a redraw");
        check(filter.Changes == 4 && filter.Suppressed == 2, "count transitions, not frames or stable changes");

        check(Show(210, Drill, 2) == 1 && Show(220, Drill, 1, on: false) == 2,
            "release the same skill if our icon is still present");
        check(Show(230, Blazing, 4) == 4 && Show(240, Drill, 2) == 4 &&
            Show(250, Drill, 5, on: false) == 5, "leave a replacement icon untouched");
        check(Show(260, Basic, 1) == 1 && Show(270, Drill, 2) == 1 &&
            Show(280, Wildfire, 1, on: false) == 1, "never restore on a different apparent skill");
        check(Show(290, Basic, 1) == 1 && Show(300, Drill, 2) == 1 &&
            Show(310, Drill, 1, button: Basic) == 1, "never restore on a reassigned slot");
        check(Show(320, Basic, 1) == 1 && Show(330, Drill, 2, actions: false) == 2,
            "non-action slots are excluded");
        foreach (var id in new uint[] { 0, 29475, 29413, SingleTarget, 1_000_004 })
            check(Show(350, Basic, 1) == 1 && Show(350, id, 2) == 2 && Show(350, Basic, 1) == 1,
                $"other jobs, pet, empty and pause reset the slot {id}");
        check(Show(380, Drill, 0) == 0 && Show(390, Drill, 2) == 2 &&
            Show(400, Basic, 1, button: 1_000_001) == 1, "invalid icons and AoE buttons are excluded");
        var changes = filter.Changes;
        filter.Forget();
        check(Show(410, Drill, 2, 1) == 2 && filter.Changes == changes && filter.Suppressed == 2,
            "module loss forgets live slots but retains counters");
    }
}
