using System.Reflection;
using System.Reflection.Emit;

internal static class AllianceRaiseTests
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void Run(Assembly wrath, Assembly kit, Func<MethodBase, Instruction[]> read,
        Action<bool, string> check)
    {
        const string ns = "WrathCombo.AutoRotation.";
        var controller = wrath.GetType(ns + "AutoRotationController", true)!;
        var settings = wrath.GetType(ns + "HealerSettingsIPCWrapper", true)!;
        foreach (var property in new[] { "AutoRez", "AutoRezOutOfParty", "AutoRezRequireSwift", "AutoCleanse" })
            check(settings.GetProperty(property, Instance)?.PropertyType == typeof(bool),
                $"Wrath exposes effective {property} setting");
        var checkTarget = controller.GetMethod("CheckRezTarget", Static)!;
        // Harmony creates fresh LocalBuilders on each inspection. Compare by slot and type.
        Instruction[] Body() => read(checkTarget).Select(i => i.Operand is LocalVariableInfo local
            ? i with { Operand = (local.LocalIndex, local.LocalType, local.IsPinned) } : i).ToArray();
        var before = Body();
        var getter = settings.GetProperty("AutoRezOutOfParty", Instance)!.GetMethod!;
        var index = Array.FindIndex(before, i => i.Op == OpCodes.Callvirt && getter.Equals(i.Operand));
        check(index >= 0 && before[index + 1].Op == OpCodes.Brtrue_S &&
            before[index + 3].Operand is MethodInfo { Name: "GetPartyMembers" },
            "Wrath checks own party when its out-of-party flag is false");
        var adapter = kit.GetType("LocalToolkit.WrathTankTargetAdapter", true)!;
        var callback = adapter.GetMethod("AllowWrathOutOfParty", Static)!;
        var filter = callback.CreateDelegate<Func<bool, bool>>();
        check(!filter(false) && filter(true), "inactive coordinator never changes effective Wrath settings");
        var rotation = kit.GetType("LocalToolkit.WrathAllianceHealing", true)!
            .GetConstructor(Instance, [typeof(Assembly)])!.Invoke([wrath]);
        check(adapter.GetMethod("CanRaiseAlliance", Static)!.Invoke(null, [rotation]) is false,
            "inactive coordination cannot initiate a second raise");
        var factory = adapter.GetMethod("CreateAllianceRaisePatch", Static)!;
        var rejected = false;
        try { factory.Invoke(null, [kit]); }
        catch (TargetInvocationException ex) when (ex.InnerException is NotSupportedException) { rejected = true; }
        check(rejected, "unknown raise target assembly rejected without disturbing normal selection");

        // Install on this isolated load only. Never run Wrath or access game services.
        var patch = factory.Invoke(null, [wrath])!;
        try
        {
            patch.GetType().GetMethod("Install", Instance)!.Invoke(patch, [true]);
            var after = Body();
            check(after.Length == before.Length + 1 && after[index + 1].Op == OpCodes.Call &&
                callback.Equals(after[index + 1].Operand) && after[index + 2].Op == OpCodes.Brtrue_S,
                "one optional callback restricts the current out-of-party decision");
            var expected = before.Select(i => i.Operand is Branch(var destination) && destination > index
                ? i with { Operand = new Branch(destination + 1) } : i);
            check(after.Take(index + 1).Concat(after.Skip(index + 2)).SequenceEqual(expected),
                "preserve Wrath distance, party membership, death delay, raise and invincibility checks");
        }
        finally { patch.GetType().GetMethod("Remove", Instance)!.Invoke(patch, null); }
        check(Body().SequenceEqual(before), "raise target patch uninstalls independently");
        CheckReserveSwiftcast(wrath, adapter, controller, read, check);
    }

    private static void CheckReserveSwiftcast(Assembly wrath, Type adapter, Type controller,
        Func<MethodBase, Instruction[]> read, Action<bool, string> check)
    {
        var factory = adapter.GetMethod("CreateReserveRaiseSwiftcastPatch", Static, [typeof(Assembly)])!;
        var unknown = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("WrathCombo") { Version = new Version(1, 0, 4, 30) }, AssemblyBuilderAccess.RunAndCollect);
        var rejected = false;
        try { factory.Invoke(null, [unknown]); }
        catch (TargetInvocationException ex) when (ex.InnerException is NotSupportedException) { rejected = true; }
        check(rejected, "unknown Wrath version rejected before patching RezParty");

        var skip = adapter.GetMethod("SkipRaiseSwiftcast", Static, [typeof(uint), typeof(bool), typeof(bool)])!;
        var skipReady = skip.CreateDelegate<Func<uint, bool, bool, bool>>();
        check(!skipReady(7561, false, false) && !skipReady(7561, true, false) &&
            !skipReady(7561, false, true) && !skipReady(7561, true, true),
            "Swiftcast readiness always returns false at reserved raise sites");
        var rez = controller.GetMethod("RezParty", Static)!;
        var ready = wrath.GetType("WrathCombo.CustomComboNS.Functions.CustomComboFunctions", true)!
            .GetMethod("ActionReady", Static, [typeof(uint), typeof(bool), typeof(bool)])!;
        // Harmony rebuilds locals and the job switch's label array on each read.
        Instruction[] Body() => read(rez).Select(i => i.Operand switch
        {
            LocalVariableInfo local => i with { Operand = (local.LocalIndex, local.LocalType, local.IsPinned) },
            Label[] labels => i with { Operand = string.Join(",", labels.Select(label => label.Id)) },
            _ => i,
        }).ToArray();
        var before = Body();
        var expected = before.ToArray();
        var replacements = 0;
        for (var i = 3; i < before.Length; i++)
        {
            if (before[i].Op != OpCodes.Call || !ready.Equals(before[i].Operand) ||
                before[i - 3].Op != OpCodes.Ldc_I4 || before[i - 3].Operand is not 7561 ||
                before[i - 2].Op != OpCodes.Ldc_I4_0 || before[i - 1].Op != OpCodes.Ldc_I4_0)
                continue;
            expected[i] = before[i] with { Operand = skip };
            replacements++;
        }
        check(replacements == 3 && expected.Count(i => ready.Equals(i.Operand)) == 1,
            "three Swiftcast readiness checks and one independent raise readiness check");
        var patch = factory.Invoke(null, [wrath])!;
        try
        {
            patch.GetType().GetMethod("Install", Instance)!.Invoke(patch, [true]);
            check(Body().SequenceEqual(expected),
                "only Swiftcast readiness operands change, preserving raise checks, branches and casts");
        }
        finally { patch.GetType().GetMethod("Remove", Instance)!.Invoke(patch, null); }
        check(Body().SequenceEqual(before), "RezParty restored after removing the Swiftcast patch");
    }
}
