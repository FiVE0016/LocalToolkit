using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

internal static class RaiseBossModTests
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static void Run(Assembly boss, Assembly rotations, Assembly toolkit, Action<bool, string> check)
    {
        var adapter = toolkit.GetType("LocalToolkit.RaiseBossMod", true)!;
        var supports = adapter.GetMethod("Supports", Static)!.CreateDelegate<Func<Assembly, Assembly, bool>>();
        check(!supports(boss, toolkit) && !supports(toolkit, rotations), "raise rejects mismatched assemblies");
        if (boss.GetName().Version is not { Major: 7, Minor: 5, Build: 8, Revision: 26 or 29 })
        {
            check(!supports(boss, rotations), "unknown raise module version remains unsupported");
            return;
        }
        check(supports(boss, rotations), "raise module identity");
        var action = boss.GetType("BossMod.ActionID", true)!;
        var queue = boss.GetType("BossMod.ActionManagerEx", true)!;
        check(queue.GetMethod("NormalizeActionForQueue", Instance, [action])?.ReturnType == action &&
            queue.GetMethods(Instance).Any(m => m.Name == "UpdateDetour"), "auto queue can distinguish Wrath manual casts");

        const string preset = """
            {"Name":"Alpha","Modules":{
                "BossMod.Autorotation.xan.HealerAI":[{"Track":"Raise","Option":"Hardcast"},
                    {"Track":"Raise","Mod":"Shift","Option":"Swiftcast"}],
                "BossMod.Autorotation.xan.Caster":[{"Track":"Addle","Option":"Enabled"}],
                "Other":[]}}
            """;
        var read = adapter.GetMethod("Read", Static)!;
        object[] Read(string name, string json) => ((IEnumerable)read.Invoke(null, [name, json])!).Cast<object>().ToArray();
        static string Get(object item, string field) => (string)item.GetType().GetProperty(field)!.GetValue(item)!;
        var a = Read("Alpha", preset);
        var b = Read("Bravo", preset.Replace("Alpha", "Bravo"));
        check(a.Length == 2 && Get(a[0], "Value") == "不用即刻 · Shift 仅即刻" &&
            Get(a[1], "Value") == "关闭", "only saved Raise options, missing row means disabled");
        var disabled = Read("Alpha", preset.Replace("Hardcast", "None"));
        var key = Get(a[0], "Key");
        check(Get(disabled[0], "Key") == key && Get(disabled[0], "Value").StartsWith("关闭"),
            "editing to None stays observable");
        check(key != Get(a[1], "Key") && key != Get(b[0], "Key") && !key.Contains("Alpha") &&
            Read("Bravo", preset).Length == 0, "per-module and per-preset keys");

        var managerType = boss.GetType("BossMod.Autorotation.RotationModuleManager", true)!;
        var manager = RuntimeHelpers.GetUninitializedObject(managerType);
        IList FieldList(string name)
        {
            var field = managerType.GetField(name, Instance)!;
            var list = (IList)Activator.CreateInstance(field.FieldType)!;
            field.SetValue(manager, list);
            return list;
        }
        var presets = FieldList("Presets");
        var modules = FieldList("_activeModules");
        foreach (var name in new[] { "Alpha", "Bravo" })
            presets.Add(Activator.CreateInstance(presets.GetType().GenericTypeArguments[0], [name]));
        var pair = modules.GetType().GenericTypeArguments[0];
        object Module(string type, int index)
        {
            var obj = RuntimeHelpers.GetUninitializedObject(rotations.GetType("BossMod.Autorotation.xan." + type, true)!);
            obj.GetType().GetField("Manager")!.SetValue(obj, manager);
            var item = Activator.CreateInstance(pair.GenericTypeArguments[1], [0, null, obj]);
            modules.Add(Activator.CreateInstance(pair, [index, item]));
            return obj;
        }
        var healerB = Module("HealerAI", 1);
        var healerA = Module("HealerAI", 0);
        var casterA = Module("Caster", 0);
        var unbound = Module("Caster", -1);
        using var owner = (IDisposable)Activator.CreateInstance(adapter, Instance, null, [null, null], null)!;
        var select = adapter.GetMethod("SelectMode", Static)!.CreateDelegate<Func<int, object, bool, int>>();
        var field = adapter.GetField("control", Instance)!;
        void Policy(bool prefer, params string[] except)
        {
            field.SetValue(owner, Activator.CreateInstance(field.FieldType, [prefer, except.ToHashSet()]));
            adapter.GetField("active", Static)!.SetValue(null, owner);
        }
        Policy(false, key);
        check(select(1, healerA, false) == 1 && select(1, healerB, false) == 3 && select(1, casterA, false) == 3,
            "exceptions follow the module and preset even out of order");
        check(select(3, healerB, true) == 1 && select(3, healerA, true) == 3,
            "managed hardcasts consume a pre-existing instant without changing the exception");
        check(select(0, healerB, true) == 0 && select(0, casterA, false) == 0 && select(2, unbound, false) == 2,
            "never enable Raise or modify an unbound module");
        Policy(true);
        check(select(3, healerA, true) == 2 && select(1, casterA, false) == 2, "both modules prefer Swiftcast");
        adapter.GetMethod("Apply", Instance)!.Invoke(owner, [null, new HashSet<string>()]);
        check(select(1, casterA, false) == 1 && select(3, healerB, true) == 3, "disable releases control");

        // Read real managed IL into a scratch instruction list. No hooks are registered.
        var harmony = Assembly.Load("0Harmony");
        var inspect = harmony.GetType("HarmonyLib.PatchProcessor")!.GetMethod("GetCurrentInstructions",
            [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
        var ins = harmony.GetType("HarmonyLib.CodeInstruction")!;
        object? Arg(object i) => ins.GetField("operand")!.GetValue(i);
        OpCode Op(object i) => (OpCode)ins.GetField("opcode")!.GetValue(i)!;
        List<Label> Labels(object i) => (List<Label>)ins.GetField("labels")!.GetValue(i)!;
        foreach (var caster in new[] { false, true })
        {
            var original = adapter.GetMethod("Target", Static)!.Invoke(null, [rotations, caster]);
            var gen = new DynamicMethod("Test", typeof(void), []).GetILGenerator();
            var input = inspect.Invoke(null, [original, 0, gen])!;
            var before = ((IEnumerable)input).Cast<object>().ToArray();
            var patch = (DynamicMethod)adapter.GetMethod("CreatePatch", Static)!.Invoke(null, [original])!;
            var code = ((IEnumerable)patch.Invoke(null, [input, gen])!).Cast<object>().ToArray();
            check(code.Length - before.Length == (caster ? 9 : 6) &&
                code.Count(i => Arg(i) is MethodInfo { Name: "SelectMode" }) == 1 &&
                code.Where(before.Contains).SequenceEqual(before), "preserve original calls and edit only Raise mode");
            if (!caster)
            {
                var pos = Array.IndexOf(code, before[48]);
                check(Op(code[pos - 5]) == OpCodes.Ldloc_1 && Op(code[pos - 4]) == OpCodes.Ldarg_0 &&
                    Equals(Arg(code[pos - 3]), Arg(before[80])) && Op(code[pos - 2]) == OpCodes.Cgt,
                    "HealerAI checks Swiftcast remaining time strictly greater than GCD");
                continue;
            }
            foreach (var (start, target) in new[] { (140, 167), (282, 307) })
            {
                var pos = Array.IndexOf(code, before[start]);
                check(Op(code[pos - 3]) == OpCodes.Ldloc_1 && Op(code[pos - 2]) == OpCodes.Ldc_I4_3 &&
                    Op(code[pos - 1]) == OpCodes.Beq && Labels(before[target]).Contains((Label)Arg(code[pos - 1])!),
                    "bypass only the Swiftcast request for SMN / RDM");
                if (start == 282)
                    check(Labels(code[pos - 3]).Contains((Label)Arg(before[260])!),
                        "RDM without Dualcast reaches the guard before Vercure");
            }
        }
    }
}
