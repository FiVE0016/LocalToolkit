using System.Reflection;

internal static class TankHealWrathTests
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private delegate bool Predicate(bool? hold, bool ordering, ref bool result);

    internal static void Run(Assembly wrath, Assembly kit, Func<MethodBase, Instruction[]> read,
        Action<bool, string> check)
    {
        var type = kit.GetType("LocalToolkit.TankHealWrath", true)!;
        var policy = type.GetMethod("UseOriginal", Static)!.CreateDelegate<Predicate>();
        foreach (var prior in new[] { true, false })
        {
            var result = prior;
            check(policy(null, false, ref result) && result == prior &&
                policy(null, true, ref result) && result == prior, "unmanaged filter and priority stay with Wrath");
            check(!policy(true, false, ref result) && result, "managed hold excludes the target");
            check(!policy(false, false, ref result) && !result, "managed release bypasses the fixed five seconds");
            result = prior;
            check(!policy(false, true, ref result) && !result, "no second Superbolide penalty after release");
        }

        var target = wrath.GetType("WrathCombo.AutoRotation.AutoRotationController+HealerTargeting", true)!;
        var immune = target.GetMethod("TargetHasImmortality", Static)!;
        var invuln = target.GetMethod("TargetHasTrueInvuln", Static)!;
        var query = target.GetMethod("HealTargets", Static)!;
        var manual = target.GetMethod("ManualTarget", Static)!;
        var area = target.GetMethod("CanAoEHeal", Static)!;
        var predicates = read(query).Select(i => i.Operand).OfType<MethodInfo>()
            .Where(m => m.Name.StartsWith("<HealTargets>", StringComparison.Ordinal))
            .SelectMany(m => read(m)).ToArray();
        check(predicates.Count(i => immune.Equals(i.Operand)) == 1 &&
            predicates.Count(i => invuln.Equals(i.Operand)) == 1, "both private checks belong to the single-target query");
        foreach (var mode in new[] { "GetHighestCurrent", "GetLowestCurrent" })
            check(read(target.GetMethod(mode, Static)!).Any(i => query.Equals(i.Operand)), mode + " uses HealTargets");
        check(!read(manual).Concat(read(area)).Any(i => query.Equals(i.Operand) ||
            immune.Equals(i.Operand) || invuln.Equals(i.Operand)), "manual targeting and area heals use neither check");

        // Inspect actual Harmony owners on an isolated Wrath load. No player or game action needed.
        var harmony = (Assembly)kit.GetType("LocalToolkit.TargetHarmonyPatch", true)!
            .GetMethod("GetAssembly", Static)!.Invoke(null, null)!;
        var info = harmony.GetType("HarmonyLib.Harmony", true)!.GetMethod("GetPatchInfo", Static)!;
        bool Patched(MethodInfo method) => info.Invoke(null, [method]) is { } patches &&
            patches.GetType().GetProperty("Owners")!.GetValue(patches) is IEnumerable<string> owners &&
            owners.Contains("local.localtoolkit.wrath-tank-healing");
        var adapter = type.GetConstructors(Instance).Single().Invoke([null, null]);
        var attach = type.GetMethod("Attach", Instance)!;
        var rejected = false;
        try { attach.Invoke(adapter, [kit]); }
        catch (TargetInvocationException ex) when (ex.InnerException is NotSupportedException) { rejected = true; }
        check(rejected && !Patched(immune) && !Patched(invuln), "unsupported build leaves healer targeting intact");
        try
        {
            attach.Invoke(adapter, [wrath]);
            check(Patched(immune) && Patched(invuln) && !Patched(query) && !Patched(manual) && !Patched(area),
                "only the two single-target invulnerability checks are patched");
            foreach (var name in new[] { "Filter", "Priority" })
            {
                object?[] args = [null, true];
                check(type.GetMethod(name, Static)!.Invoke(null, args) is true && args[1] is true,
                    name + " defers to Wrath without a candidate");
            }
            type.GetMethod("Update", Instance)!.Invoke(adapter, [false]);
            check(!Patched(immune) && !Patched(invuln), "disabling restores both original rules");
            attach.Invoke(adapter, [wrath]);
        }
        finally { ((IDisposable)adapter).Dispose(); }
        check(!Patched(immune) && !Patched(invuln), "unloading restores both original rules");
    }
}
