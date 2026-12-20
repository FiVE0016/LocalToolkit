using LocalToolkit;
using static LocalToolkit.PvpManualGuardPolicy;

internal static class ManualGuardTests
{
    internal static void Run(Action<bool, string> check)
    {
        const ulong none = 0xE0000000;
        check(ExcludeDummies(true, true, false) && ExcludeDummies(true, false, true) &&
            ExcludeDummies(true, true, true), "duel: both key targeting and rotation protect against dummy attacks");
        check(!ExcludeDummies(true, false, false) && !ExcludeDummies(false, true, true) &&
            !ExcludeDummies(false, false, true) && !ExcludeDummies(false, true, false),
            "duel: normal practice and disabled targeting plus rotation stay unchanged");
        const ulong dummy = 123, opponent = 456;
        check(Target(none, dummy, opponent, false) == dummy && Target(0, 0, dummy, true) == dummy &&
            Target(dummy, 0, opponent, false) == dummy, "duel: catch a queued, selected or resolved dummy");
        check(Target(opponent, 0, dummy, true) == opponent && Target(none, opponent, dummy, false) == opponent &&
            Target(none, 0, dummy, true, soft: true) == 0,
            "duel: an old hard target cannot override the opponent or an ambiguous soft target");
        check(Target(101, 0, 103, true) == 101 && Target(101, 101, 103, false) == 101,
            "manual: explicit and already routed targets take priority");
        check(Target(101, 102, 103, false) == 0 && Target(101, 0, 103, false, true) == 0 &&
            Target(0, 0, 103, true, true) == 0, "manual: conflicting queue or soft target waits for final execution");
        check(Target(none, 102, 103, false) == 102 && Target(0, 102, 103, false) == 102,
            "manual: queued actions keep their victim after a target change");
        check(Target(none, 0, 103, true) == 103 && Target(0, none, 103, true) == 103,
            "manual: ordinary presses may use the selected player");
        check(Target(0, 0, 103, false) == 0 && Target(none, none, 103, false) == 0,
            "manual: no hard target fallback for soft, queued and location requests");
        check(Target(ulong.MaxValue, 102, 103, true) == 0 && Target(none, 0, none, true) == 0,
            "manual: invalid targets are left to the game");
        foreach (var job in new uint[] { 19, 21, 32, 37, 24, 28, 33, 40, 20, 22, 30, 34, 39, 41, 23, 31, 38, 25, 27, 35, 42 })
            check(Directed(PvpTargetPolicy.BasicAttack(job), true, true, false,
                    job is 24 or 28 or 33 or 40 or 25 or 27 or 35 or 42 ? 2u : 3u,
                    job is 24 or 28 or 33 or 40 or 25 or 27 or 35 or 42 or 23 or 31 ? 25 : job == 38 ? 15 : 5),
                $"manual: resolved basic action for job {job}");
        check(!Directed(PvpTargetPolicy.SingleTarget, true, true, false, 3, 25) &&
            !Directed(0, true, true, false, 3, 25), "manual: unresolved Wrath action is never blocked");
        check(Directed(29415, true, true, false, 15, 50) && Directed(43251, true, true, false, 4, 40),
            "manual: hostile limit break and role action");
        check(!Directed(41498, true, true, false, 15, 30, mixed: true) &&
            Directed(41498, true, true, false, 15, 30, mixed: true, final: true),
            "manual: hybrid actions wait for a resolved enemy at execution");
        check(!Directed(29402, false, true, false, 3, 25) && !Directed(29054, true, false, false, 4, 0) &&
            !Directed(29225, true, false, false, 2, 30) && !Directed(29412, true, false, true, 4, 25),
            "manual: PvE, self, friendly and ground actions pass");
        foreach (var dash in new uint[] { 29261, 29484, 29660, 39184 })
            check(!Directed(dash, true, true, false, 4, 20), $"manual: non-damaging dash {dash}");
        check(Sent(true, 1, 2) && Sent(true, ushort.MaxValue, 1) && !Sent(false, 1, 2) &&
            !Sent(true, 1, 1) && !Sent(true, 1, 0), "manual: only accepted new nonzero sequences count");
    }
}
