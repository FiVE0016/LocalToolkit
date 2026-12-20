using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using BF = System.Reflection.BindingFlags;

// Inspect Harmony's effective instructions in this process only. Never construct a plugin
// or execute Wrath's Invoke method, which needs live player and target state.
if (args.Length != 3) throw new ArgumentException("Expected <hooks-directory> <WrathCombo.dll> <LocalToolkit.dll>");
var paths = args.Select(Path.GetFullPath).ToArray();
const BF Static = BF.Static | BF.NonPublic | BF.Public;
const BF Instance = BF.Instance | BF.NonPublic | BF.Public;
var checks = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL " + label);
    checks++;
}

var context = AssemblyLoadContext.Default;
context.Resolving += (c, n) => Resolve(c, paths[0], n);
static Assembly? Resolve(AssemblyLoadContext c, string directory, AssemblyName name)
{
    var path = Path.Combine(directory, name.Name + ".dll");
    return File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
}
context.LoadFromAssemblyPath(Path.Combine(paths[0], "Dalamud.dll"));
var harmony = context.LoadFromAssemblyPath(Path.Combine(paths[0], "0Harmony.dll"));
var current = harmony.GetType("HarmonyLib.PatchProcessor", true)!.GetMethod("GetCurrentInstructions",
    [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
var instruction = harmony.GetType("HarmonyLib.CodeInstruction", true)!;
var opcode = instruction.GetField("opcode")!;
var operand = instruction.GetField("operand")!;
var labels = instruction.GetField("labels")!;
var kit = new AssemblyLoadContext("kit", true).LoadFromAssemblyPath(paths[2]);
var factory = kit.GetType("LocalToolkit.WrathPvpMonkFix", true)!.GetMethod("CreatePatch", Static)!;
var resolver = kit.GetType("LocalToolkit.PvpWrathResolver", true)!;
var bind = resolver.GetMethod("Bind", Static, [typeof(Assembly), typeof(object)])!;

Instruction[] Read(MethodBase method)
{
    var code = ((IEnumerable)current.Invoke(null, [method, int.MaxValue, null])!).Cast<object>().ToArray();
    // Harmony may give multiple labels to the same destination. Compare control flow by index.
    var positions = new Dictionary<Label, int>();
    for (var i = 0; i < code.Length; i++)
        foreach (var label in (IEnumerable<Label>)labels.GetValue(code[i])!) positions.Add(label, i);
    return code.Select(item => new Instruction((OpCode)opcode.GetValue(item)!,
        operand.GetValue(item) is Label label ? new Branch(positions[label]) : operand.GetValue(item))).ToArray();
}

static IEnumerable<MethodBase> Bodies(Type type)
{
    const BF flags = BF.DeclaredOnly | BF.Instance | BF.Static | BF.Public | BF.NonPublic;
    foreach (var method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
        if (method.GetMethodBody() != null) yield return method;
    foreach (var nested in type.GetNestedTypes(BF.Public | BF.NonPublic))
        foreach (var method in Bodies(nested)) yield return method;
}

static bool WritesGameTarget(Instruction instruction)
{
    static bool NativeSetter(string name) => name is "SetHardTarget" or "SetSoftTarget" or
        "SetTargetId" or "SetSoftTargetId" or "SetFocusTargetByObjectId" or "HandleTargetingKeybinds";

    // Wrath's private recommendation context is independent of Dalamud's target manager.
    if (instruction.Operand is MethodBase method)
        return NativeSetter(method.Name) ||
               ((method.DeclaringType?.Name is "ITargetManager" or "TargetManager" or "TargetSystem") &&
                method.Name.StartsWith("set_", StringComparison.Ordinal));

    // Also reject native writes through a field address or generated function pointer.
    if (instruction.Operand is not FieldInfo field) return false;
    if (field.DeclaringType?.DeclaringType?.Name is "TargetSystem" or "Character")
        return NativeSetter(field.Name);
    return (instruction.Op == OpCodes.Stfld || instruction.Op == OpCodes.Ldflda) &&
           (field.DeclaringType?.Name is "TargetSystem" or "Character") &&
           field.Name is "Target" or "SoftTarget" or "TargetObjectId" or "TargetId" or "SoftTargetId" or
               "FocusTarget" or "PreviousTarget" or "GPoseTarget" or "MouseOverTarget" or "MouseOverNameplateTarget";
}

var combat = kit.GetType("LocalToolkit.PvpCombatModule", true)!;
var bodies = Bodies(combat).Concat(Bodies(resolver)).ToArray();
Check(bodies.Any(m => m.Name == "TryRoute") && bodies.Any(m => m.Name == "Rotate") &&
    bodies.Any(m => m.Name == "PlanCombo"), "PvP routing and rotation bodies");
foreach (var body in bodies)
    Check(!Read(body).Any(WritesGameTarget), $"game target write in {body.DeclaringType}.{body.Name}");

var rejected = false;
try { rejected = factory.Invoke(null, [Assembly.GetExecutingAssembly()]) == null; }
catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException or
    NotSupportedException or ArgumentException or TypeLoadException or MissingMethodException) { rejected = true; }
Check(rejected, "unknown assembly rejected");

for (var round = 0; round < 2; ++round)
{
    var loader = new AssemblyLoadContext("wrath" + round, true);
    loader.Resolving += (c, n) => Resolve(c, Path.GetDirectoryName(paths[1])!, n);
    using var source = File.OpenRead(paths[1]);
    var wrath = loader.LoadFromStream(source);
    WrathModeTests.Run(wrath, kit, Read, Check);
    RaiseWrathTests.Run(wrath, kit, Check);
    TankHealWrathTests.Run(wrath, kit, Read, Check);
    // Bind the resolver against this load only. Do not install Wrath hooks or call its delegates.
    var replacer = RuntimeHelpers.GetUninitializedObject(wrath.GetType("WrathCombo.Core.ActionReplacer", true)!);
    Check(resolver.IsInstanceOfType(bind.Invoke(null, [wrath, replacer])), $"Wrath resolver binding round {round + 1}");
    var presetType = wrath.GetType("WrathCombo.Combos.Preset", true)!;
    var pldOptions = new[] { "Burst", "ShieldSmite", "Imperator", "Confiteor", "HolySpirit", "Intervene",
        "Intervene_Melee", "PhalanxCombo", "Sheltron", "Rampart" };
    for (var i = 0; i < pldOptions.Length; ++i)
        Check(Convert.ToInt32(Enum.Parse(presetType, "PLDPvP_" + pldOptions[i])) == 121000 + i,
            $"Wrath PLD child preset {pldOptions[i]}");
    var integers = wrath.GetType("WrathCombo.Core.Configuration", true)!.GetProperty("CustomIntValues", Static);
    Check(integers?.GetMethod?.ReturnType == typeof(Dictionary<string, int>), "read-only PLD and WAR settings source");
    foreach (var (name, expected) in new[] {
        ("BurstMode", 128000), ("BurstMode_Bloodwhetting", 128001), ("BurstMode_Blota", 128003),
        ("BurstMode_PrimalRend", 128004), ("BurstMode_InnerChaos", 128005), ("BurstMode_Orogeny", 128006),
        ("BurstMode_Onslaught", 128007), ("BurstMode_PrimalScream", 128008), ("Rampart", 128009) })
        Check(Convert.ToInt32(Enum.Parse(presetType, "WARPvP_" + name)) == expected, $"Wrath WAR preset {name}");
    foreach (var (preset, expected) in new[] { ("SMNPvP_BurstMode_MountainBuster", 127004), ("SMNPvP_BurstMode_Slipstream", 127005) })
        Check(Convert.ToInt32(Enum.Parse(presetType, preset)) == expected, $"Wrath SMN child preset {preset}");
    var service = wrath.GetType("WrathCombo.Services.Service", true)!;
    var provider = service.GetProperty("ActionReplacer", BF.Static | BF.NonPublic)!;
    Check(provider.PropertyType.GetProperty("ActionReplacingEnabled")?.GetMethod?.ReturnType == typeof(bool),
        "Wrath action replacer readiness");
    var helper = wrath.GetType("WrathCombo.Native.CustomActionHelper", true)!;
    var enabled = helper.GetMethod("CustomActionEnabled", BF.Static | BF.Public)!;
    var button = Enum.Parse(enabled.GetParameters().Single().ParameterType, "SingleTargetDPS");
    Check(enabled.ReturnType == typeof(bool) && helper.GetMethod("GetActionId", Static)!
        .Invoke(null, [button]) is 1_000_000u, "Wrath ST button contract");
    var method = wrath.GetType("WrathCombo.Combos.PvP.MNKPvP+MNKPvP_Burst", true)!
        .GetMethod("Invoke", Instance | BF.DeclaredOnly, [typeof(uint)])!;
    var before = Read(method);
    Check(before.Length == 206 && before[53].Operand is 3170 && before[54].Operand is MethodInfo { Name: "HasStatus" } &&
        before[55].Operand is Branch(61) && before[56].Operand is MethodInfo { Name: "get_ComboAction" } &&
        before[57].Operand is 41446 && before[58].Operand is Branch(61) &&
        before[59].Op == OpCodes.Ldarg_1 && before[60].Op == OpCodes.Ret, "known early return");
    Check(before[162].Operand is 29476 && before[165].Operand is MethodInfo { Name: "ActionReady" },
        "original readiness chain");

    var patch = factory.Invoke(null, [wrath]) ?? throw new InvalidOperationException("Verified Wrath build rejected");
    var type = patch.GetType();
    try
    {
        type.GetMethod("Install", Instance)!.Invoke(patch, [true]);
        var after = Read(method);
        Check(after.Length == before.Length + 3, "single three-instruction insertion");
        var expected = before.Select(i => i.Operand is Branch(var destination) && destination >= 59
            ? i with { Operand = new Branch(destination + 3) } : i);
        Check(after.Take(59).Concat(after.Skip(62)).SequenceEqual(expected),
            "all original instructions and branch targets retained, including rejected inputs and other returns");
        Check(after[59].Op == OpCodes.Ldarg_1 && after[60].Op == OpCodes.Ldc_I4 &&
            after[60].Operand is 1_000_000 && after[61].Op == OpCodes.Beq && after[61].Operand is Branch(165),
            "only the single-target virtual key reaches the existing readiness chain");
        Check(after[62].Op == OpCodes.Ldarg_1 && after[63].Op == OpCodes.Ret,
            "ordinary action IDs return unchanged");
    }
    finally { type.GetMethod("Remove", Instance)!.Invoke(patch, null); }
    Check(Read(method).SequenceEqual(before), "unpatched body restored");
    loader.Unload();
}
Console.WriteLine($"Passed {checks} PvP monk checks over two offline patch/unpatch cycles.");

readonly record struct Branch(int Destination);
readonly record struct Instruction(OpCode Op, object? Operand);
