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
        check(Show(420, Basic, 1) == 1 && Show(440, 43251, 6) == 1 && Show(460, Basic, 1) == 1,
            "MCH Eagle Eye Shot no longer bypasses icon stability");
        check(!PvpMachinistPolicy.PlayerSkill(43251), "role icon does not expand automatic attack eligibility");

        foreach (var job in Enumerable.Range(1, 50).Select(i => (uint)i))
        {
            check(PvpIconFilter.Enabled(431, job, true, true) == (BasicAttack(job) != 0),
                $"Seal Rock jobs {job}");
            check(!PvpIconFilter.Enabled(431, job, false, true) &&
                PvpIconFilter.Enabled(888, job, true, true) == (job == Job) &&
                !PvpIconFilter.Enabled(0, job, true, true), $"job and map scope {job}");
        }
        check(!PvpIconFilter.Enabled(431, Job, true, false) && PvpIconFilter.Enabled(431, 21, true, false),
            "MCH opt-out does not change WAR");

        var rock = new PvpIconFilter(1);
        uint Render(long now, uint action, uint icon) =>
            rock.Update(0, now, true, SingleTarget, true, action, icon, pin: 1, fresh: true);
        check(Render(0, Basic, 1) == 1 && Render(30, 43251, 2) == 1 &&
            Render(60, SingleTarget, 9) == 1 && Render(80, Basic, 1) == 1,
            "role and unresolved ST transient cannot flash through");
        for (var i = 0; i < 16; ++i)
        {
            var t = 300 + i * 350;
            var (skill, image) = i % 2 == 0 ? (Drill, 2u) : (Wildfire, 3u);
            check(Render(t, skill, image) == 1 && Render(t + 349, skill, image) == 1,
                $"suppress alternating icons slower than the old debounce {i}");
        }
        check(Render(6449, Wildfire, 3) == 1 && Render(6450, Wildfire, 3) == 1 &&
            Render(9000, Drill, 2) == 1 && Render(12000, Drill, 2) == 1,
            "slow recommendation changes cannot bypass a fixed icon");
        check(Render(12100, 1_000_004, 7) == 1 && Render(12200, Drill, 2) == 1 &&
            Render(12300, 0, 0) == 1 && Render(12400, SingleTarget, uint.MaxValue) == 1,
            "pause, empty, unresolved frames preserve the command icon");
        rock.Forget();
        check(rock.Update(0, 12500, true, SingleTarget, true, 29075, 5, pin: 4) == 4 &&
            rock.Update(0, 12510, false, SingleTarget, true, 29075, 4, pin: 4) == 5,
            "new job icon and original on disable");
    }
}
