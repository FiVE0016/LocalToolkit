using System.Reflection;

internal static class RaiseWrathTests
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    internal static void Run(Assembly wrath, Assembly kit, Action<bool, string> check)
    {
        var type = kit.GetType("LocalToolkit.RaiseWrath", true)!;
        var key = type.GetMethod("Key", Static)!.CreateDelegate<Func<uint, uint, string?>>();
        var resolve = type.GetMethod("Resolve", Static)!
            .CreateDelegate<Func<uint, uint, bool?, bool, bool, bool, uint>>();
        foreach (var (job, spell, role) in new (uint, uint, string)[]
        {
            (6, 125, "Healer"), (24, 125, "Healer"), (28, 173, "Healer"), (33, 3603, "Healer"),
            (40, 24287, "Healer"), (27, 173, "Caster"), (35, 7523, "Caster"), (36, 18317, "Caster"),
        })
        {
            check(key(job, spell) == "Wrath." + role && key(job, 7561) == null, "only forward raises for job " + job);
            check(resolve(spell, spell, true, false, false, true) == 7561 &&
                resolve(spell, 7561, true, false, true, true) == spell &&
                resolve(spell, 7561, true, false, false, false) == spell &&
                resolve(spell, 7561, false, false, false, true) == spell, "prefer, instant, cooldown and reserve " + job);
            check(resolve(spell, 7561, null, false, false, true) == 7561 &&
                resolve(spell, spell, null, false, false, true) == spell &&
                resolve(spell, 7561, null, true, false, true) == spell &&
                resolve(spell, spell, true, true, false, true) == spell, "manual exception never redirects automatic raise");
        }
        check(key(24, 173) == null && key(26, 173) == null && key(35, 7514) == null &&
            key(27, 29402) == null, "unrelated and mismatched actions excluded");
        check(resolve(125, 7430, false, false, false, true) == 7430 &&
            resolve(7523, 7514, false, false, false, true) == 7514 &&
            resolve(125, 1000004, true, true, false, true) == 1000004,
            "keep manual Thin Air, Vercure and blocked actions");

        var begin = type.GetMethod("BeginAuto", Static)!;
        var end = type.GetMethod("EndAuto", Static)!;
        var auto = type.GetField("automatic", Static)!;
        object?[] outer = [null], inner = [null];
        begin.Invoke(null, outer);
        begin.Invoke(null, inner);
        end.Invoke(null, inner);
        check(outer[0] is false && inner[0] is true && auto.GetValue(null) is true, "nested scope keeps outer raise guard");
        end.Invoke(null, outer);
        check(auto.GetValue(null) is false, "leaving outer scope restores manual handling");

        var binding = type.GetNestedType("Binding", BindingFlags.NonPublic)!;
        var construct = binding.GetConstructor(Instance, [typeof(Assembly)])!;
        var rejected = false;
        try { construct.Invoke([kit]); }
        catch (TargetInvocationException ex) when (ex.InnerException is NotSupportedException) { rejected = true; }
        check(rejected, "unsupported player binding rejected");
        var bound = construct.Invoke([wrath]);

        // Fabricate only raw option containers; no IPC, file reads, Wrath setup or player access.
        var preset = wrath.GetType("WrathCombo.Combos.Preset", true)!;
        var actions = Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(preset))!;
        var add = actions.GetType().GetMethod("Add")!;
        var settings = Activator.CreateInstance(wrath.GetType("WrathCombo.AutoRotation.HealerSettings", true)!)!;
        var read = binding.GetMethod("ReadRaw", Instance)!;
        string[] Raw() => ((object[])read.Invoke(bound, [actions, settings])!)
            .Select(s => (string)s.GetType().GetProperty("Value")!.GetValue(s)!).ToArray();
        add.Invoke(actions, [Enum.ToObject(preset, 13406)]);
        add.Invoke(actions, [Enum.ToObject(preset, 17027)]);
        check(Raw().SequenceEqual(["关闭", "关闭", "关闭"]), "reverse bindings do not enable raise buttons");
        add.Invoke(actions, [Enum.ToObject(preset, 100010)]);
        check(Raw().SequenceEqual(["开启", "关闭", "关闭"]), "read live raw healer preset");
        add.Invoke(actions, [Enum.ToObject(preset, 100021)]);
        settings.GetType().GetField("AutoRezRequireSwift")!.SetValue(settings, true);
        check(Raw().SequenceEqual(["开启", "开启", "开启"]), "detect live caster and auto-require edits");

        var adapter = type.GetConstructors(Instance).Single().Invoke([null, null]);
        var apply = type.GetMethod("Apply", Instance)!;
        var current = type.GetField("binding", Instance)!;
        var exceptions = new HashSet<string> { "Wrath.Caster" };
        bool Installed(string field)
        {
            var patch = binding.GetField(field, Instance)!.GetValue(bound)!;
            return patch.GetType().GetProperty("Installed", Instance)!.GetValue(patch) is true;
        }
        try
        {
            current.SetValue(adapter, bound);
            apply.Invoke(adapter, [true, exceptions]);
            check(Installed("Button") && Installed("Scope"), "install hotbar and automatic scope together");
            check(type.GetField("caster", Instance)!.GetValue(adapter) == null &&
                type.GetField("healer", Instance)!.GetValue(adapter) is true, "one group can opt out independently");
            apply.Invoke(adapter, [null, exceptions]);
            check(!Installed("Scope") && !Installed("Button") && current.GetValue(adapter) == null,
                "stopping management detaches both guards");
            current.SetValue(adapter, bound);
            apply.Invoke(adapter, [false, exceptions]);
            check(Installed("Button") && Installed("Scope"), "re-enable after immediate disable");
        }
        finally { ((IDisposable)adapter).Dispose(); }
        check(!Installed("Scope") && !Installed("Button") && Raw().SequenceEqual(["开启", "开启", "开启"]),
            "dispose restores Wrath without writing user settings");
    }
}
