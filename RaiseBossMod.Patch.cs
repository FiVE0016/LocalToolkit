using System.Collections;
using System.Reflection;
using System.Reflection.Emit;

namespace LocalToolkit;

// Pin each audited core to its matching rotation module. A mix of two
// individually supported releases must never pass the adapter checks.
internal static class BossModRotationBuild
{
    private static Guid RotationModule(Assembly main)
    {
        if (main.IsDynamic || main.GetName() is not { Name: "BossMod",
                Version: { Major: 7, Minor: 5, Build: 8, Revision: var revision } }) return Guid.Empty;
        var id = main.ManifestModule.ModuleVersionId;
        return revision switch
        {
            26 when id == new Guid("88a70de2-30c3-48cd-93c9-6dffc138f436") =>
                new Guid("a873b899-6785-4b83-babd-80644b181332"),
            29 when id == new Guid("0044a2ad-e0c1-476f-9d63-8cf20d646c80") =>
                new Guid("668518eb-4e3b-469f-bbd3-e35aaf1853c5"),
            _ => Guid.Empty,
        };
    }

    internal static bool SupportsMain(Assembly main) => RotationModule(main) != Guid.Empty;

    internal static bool SupportsPair(Assembly main, Assembly rotations)
    {
        var expected = RotationModule(main);
        return expected != Guid.Empty && !rotations.IsDynamic &&
            rotations.GetName().Name == "BossMod.Autorotation" &&
            rotations.GetName().Version == main.GetName().Version &&
            rotations.ManifestModule.ModuleVersionId == expected;
    }
}

internal sealed partial class RaiseBossMod
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    private static bool Supports(Assembly main, Assembly plugin) =>
        BossModRotationBuild.SupportsPair(main, plugin);

    private static MethodInfo Target(Assembly assembly, bool caster)
    {
        var method = assembly.GetType(caster ? Caster : Healer, true)!
            .GetMethod(caster ? "Execute" : "AutoRaise",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)!;
        var expected = caster ? "CB8E3B00C857466CD8D5F8BE7544FDCE1BB909DEC4F324B5797E14D1461AF53C"
            : "6E7480FB8D7655399286C0F8554BCB05EBCC3D3A332755A593B04FBB11BEF52E";
        if (PluginCompatibility.Fingerprint(method) != expected)
            throw new NotSupportedException("BossMod 复活方法已更改。");
        return method;
    }

    private void Install(Assembly assembly)
    {
        var patch = typeof(RaiseBossMod).GetMethod(nameof(CreatePatch), PrivateStatic)!;
        foreach (var target in new[] { Target(assembly, false), Target(assembly, true) })
        {
            var handle = new TargetHarmonyPatch(target, patch, Owner);
            handle.Install(asTranspiler: true);
            installed.Add(handle);
        }
    }

    private static DynamicMethod CreatePatch(MethodBase original)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("BossRaise", sequence, [sequence, typeof(ILGenerator)],
            typeof(RaiseBossMod).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(original.DeclaringType!.FullName == Caster ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Call, typeof(RaiseBossMod).GetMethod(nameof(Rewrite), PrivateStatic)!);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    // Change the local RaiseStrategy value only. Healing, targeting, Addle and any
    // other references to Swiftcast in BossMod must continue down their own paths.
    private static IEnumerable Rewrite(IEnumerable instructions, ILGenerator generator, bool caster)
    {
        var code = instructions.Cast<object>().ToArray();
        if (code.Length != (caster ? 329 : 138)) throw new NotSupportedException();
        var type = code[0].GetType();
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var labels = type.GetField("labels")!;
        var make = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var read = caster ? 67 : 47;
        bool Is(int i, OpCode op) => Equals(opcode.GetValue(code[i]), op);
        object? Argument(int i) => operand.GetValue(code[i]);
        if (!Is(read - 1, OpCodes.Ldflda) || Argument(read - 1) is not FieldInfo { Name: "Raise" } ||
            !Is(read, OpCodes.Call) || Argument(read) is not MethodInfo { Name: "get_Value", ReturnType.Name: "RaiseStrategy" } ||
            !Is(read + 1, caster ? OpCodes.Stloc_1 : OpCodes.Stloc_3) ||
            !caster && (!Is(78, OpCodes.Ldloc_1) || !Is(79, OpCodes.Ldarg_0) ||
                !Is(80, OpCodes.Call) || Argument(80) is not MethodInfo { Name: "get_GCD" } ||
                !Is(81, OpCodes.Ble_Un_S)) ||
            caster && (!Is(140, OpCodes.Ldloc_1) || !Equals(Argument(146), 7561) || !Is(167, OpCodes.Ldarg_0) ||
                !Is(282, OpCodes.Ldloc_S) || !Equals(Argument(288), 7561) || !Is(307, OpCodes.Ldarg_0) ||
                !Equals(Argument(310), 7514)))
            throw new NotSupportedException("BossMod 复活控制流与预期不符。");

        void Emit(OpCode op, object? value = null) => result.Add(make.Invoke([op, value]));
        List<Label> Labels(object instruction) => (List<Label>)labels.GetValue(instruction)!;
        // Caster has no native Hardcast mode. Local value 3 skips its Swiftcast
        // requests and rejoins the original Resurrection / Vercure fallback.
        void SkipSwiftcast(int index, int destination)
        {
            var skip = generator.DefineLabel();
            Labels(code[destination]).Add(skip);
            var load = make.Invoke([OpCodes.Ldloc_1, null]);
            Labels(load).AddRange(Labels(code[index]));
            Labels(code[index]).Clear();
            result.Add(load);
            Emit(OpCodes.Ldc_I4_3);
            Emit(OpCodes.Beq, skip);
        }

        for (var i = 0; i < code.Length; i++)
        {
            if (caster && i == 140) SkipSwiftcast(i, 167);
            if (caster && i == 282) SkipSwiftcast(i, 307);
            result.Add(code[i]);
            if (i != read) continue;
            Emit(OpCodes.Ldarg_0);
            if (caster) Emit(OpCodes.Ldc_I4_0);
            else
            {
                // Compare the same buff duration and GCD used by the native instant branch.
                Emit(OpCodes.Ldloc_1);
                Emit(OpCodes.Ldarg_0);
                Emit(OpCodes.Call, Argument(80));
                Emit(OpCodes.Cgt);
            }
            Emit(OpCodes.Call, typeof(RaiseBossMod).GetMethod(nameof(SelectMode), PrivateStatic)!);
        }
        return result;
    }
}
