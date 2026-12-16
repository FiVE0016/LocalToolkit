using LocalToolkit;
using static LocalToolkit.PvpGuardPolicy;

internal static class GuardPolicyTests
{
    internal static void Run(Action<bool, string> check)
    {
        static bool Block(uint action, uint hp, uint guard = 3054, int shield = 0, uint[]? self = null,
            uint[]? extra = null, bool own = false, uint zone = 431) =>
            Skip(true, action, hp, 60000, shield, [guard, ..extra ?? []], self ?? [], zone, own);
        foreach (var guard in new uint[] { 3054, 3673 })
        {
            foreach (var id in new uint[] { 29083, 29485, 43245, 29432, 29553 })
                check(RemovesGuard(id) && !Block(id, 60000, guard), $"guard permits {id}");
            check(!Block(29405, 4500, guard) && Block(29405, 4501, guard), "Frontline Drill ignores only Guard");
            check(!Block(29405, 9000, guard, self: [3158]) && Block(29405, 9001, guard, self: [3158]),
                "Analysis must already be present for doubled Drill");
            check(Block(29405, 8000, guard) && Block(29405, 4400, guard, 1) &&
                Block(29405, 3400, guard, extra: [1978]), "no assumed buff, hidden shield or ignored mitigation");
            check(!Block(29405, 8200, guard, zone: 1032) && Block(29405, 8200, guard, zone: 431),
                "Crystalline Conflict and Frontline use separate damage margins");
            check(Block(29405, 4400, guard, self: [3256]) && Block(29405, 4400, guard, self: [3106]),
                "outgoing damage penalties are respected");
            check(!Block(43251, 5400, guard) && Block(43251, 5401, guard) &&
                !Block(43248, 8100, guard) && Block(43248, 8101, guard), "guard-piercing role actions");
            check(!Block(29490, 4050, guard) && !Block(29503, 5400, guard) &&
                !Block(39174, 1800, guard) && !Block(41490, 3150, guard), "other guard-piercing job attacks");
            foreach (var id in new uint[] { 29409, 41470, 29412, 29716, 1000000 })
                check(Block(id, 1, guard), $"no projected DoT, detonation or unknown damage for {id}");
            foreach (var id in new uint[] { 1301, 1302, 3039, 3119, 1420 })
                check(Block(29405, 1, guard, extra: [id]) && Block(29515, 1, guard, extra: [id]),
                    $"protection {id} takes precedence");
            check(!Block(29515, 29999, guard, 25) && Block(29516, 30000, guard) &&
                !Block(41458, 14999, guard) && Block(41458, 15000, guard), "strict job-specific instant defeat");
            check(!Block(29537, 56000, guard, 5, extra: [3202], own: true) &&
                Block(29537, 56000, guard, 10, extra: [3202], own: true) &&
                Block(29537, 56000, guard, extra: [3202]), "own Kuzushi only and no shield bypass");
        }
        check(!Block(29405, 4000) && Block(29402, 4000) && Block(29402, 3000) &&
            Block(29402, 2999), "lethal Drill grants no other action a free pass, even below five percent");
        check(!Block(29402, 27) && Block(29402, 28) && !Block(29402, 1300, 3673) && Block(29402, 1400, 3673),
            "normal action checked after actual Guard or Weakened Guard reduction");
        check(!Block(29415, 180) && Block(29415, 181) && !Block(29415, 9000, 3673),
            "Marksman's Spite still takes Guard reduction");
        check(!Skip(false, 29402, 60000, 60000, 0, [3054], [], 431) &&
            !Skip(true, 29402, 60000, 60000, 0, [3021, 4303, 4283], [], 431),
            "disabled filter and non-Guard effects do not interfere");
        foreach (var id in new uint[] { 29080, 29094, 29095, 29130, 29412, 29422, 29513, 29673, 29736, 41433,
            41470, 43243, 43252 })
            check(NeedsEnemy(id), $"self or ground offense {id} must retain an eligible contact");
        check(NeedsEnemy(29483, 66, 0) && !NeedsEnemy(29483, 65, 0), "Earth's Reply can still heal its user");
        foreach (var mixed in new uint[] { 29255, 29266, 29267, 39215 })
            check(NeedsEnemy(mixed, 100, 0) && !NeedsEnemy(mixed, 100, 2),
                $"dual-use skill {mixed} still supports injured allies");
        check(!NeedsEnemy(29266, 50, 0) && !NeedsEnemy(29267, 60, 0), "Sage can protect self");
        foreach (var id in new uint[] { 29054, 29069, 29237, 29432, 29553, 29678, 41501, 43244, 43249 })
            check(!NeedsEnemy(id), $"support, survival or guard break {id} needs no exposed contact");
    }
}
