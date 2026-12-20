using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text.RegularExpressions;

internal sealed class LazyLootUiTests(Assembly plugin, Assembly kit, Dictionary<string, string> dict)
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private readonly Type main = plugin.GetType("LazyLoot.LazyLoot", true)!;
    private readonly MethodInfo pageName = plugin.GetType("LazyLoot.ConfigUi", true)!.GetMethod("NameOf", Static)!;
    private string[]? originalPages;
    private object? inspected;
    private bool? lastState;

    private static void Verify(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("LazyLoot " + name);
    }

    internal void Check(bool enabled, object? current)
    {
        Verify(enabled == (current != null), "switch state");
        var pages = Enum.GetValues(pageName.GetParameters()[0].ParameterType).Cast<object>()
            .Select(page => (string)pageName.Invoke(null, [page])!).ToArray();
        originalPages ??= pages;
        Verify(pages.SequenceEqual(originalPages.Select(p => enabled ? dict.GetValueOrDefault(p, p) : p)), "page labels and restore");
        if (enabled) Verify(pages.All(p => p == "FULF" || p.Any(c => c >= 0x4e00)), "untranslated page");
        var parse = main.GetMethod("GetResult", Static)!;
        foreach (var (command, index) in new[] { ("need", 0), ("greed", 1), ("pass", 2) })
            Verify(Equals(parse.Invoke(null, [command]), index), "command " + command);
        if (lastState != enabled) CheckResult(enabled);
        lastState = enabled;
        if (!enabled || ReferenceEquals(current, inspected)) return;
        inspected = current;
        Verify(((IReadOnlyList<string>)current!.GetType().GetProperty("Unmatched")!.GetValue(current)!).Count == 0, "skipped sites");
        Inspect((IEnumerable)current.GetType().GetField("patches", Instance)!.GetValue(current)!);
    }

    // Use the real result formatter with private, in-memory chat and toast sinks.
    // No loot window, plugin instance, saved settings or actual rolls are involved.
    private void CheckResult(bool enabled)
    {
        var context = AssemblyLoadContext.GetLoadContext(plugin)!;
        var svc = context.LoadFromAssemblyName(plugin.GetReferencedAssemblies().Single(a => a.Name == "ECommons"))
            .GetType("ECommons.DalamudServices.Svc", true)!;
        var config = main.GetField("Config", Static)!;
        var previous = config.GetValue(null);
        var sinks = new[] { "Chat", "Toasts" }.Select(n => svc.GetProperty(n, Static)!).ToDictionary(p => p, p => p.GetValue(null));
        var messages = new List<string>();
        try
        {
            foreach (var property in sinks.Keys)
            {
                var proxy = (Stub)DispatchProxy.Create(property.PropertyType, typeof(Stub));
                proxy.Call = (_, args) => { messages.Add(args[0]!.ToString()!); return null; };
                property.SetValue(null, proxy);
            }
            config.SetValue(null, Activator.CreateInstance(config.FieldType));
            main.GetMethod("ShowResult", Static)!.Invoke(null, [1, 2, 0]);
            Verify(messages.Count == 2 && messages[0] == messages[1], "chat and quest toast");
            Verify(enabled ? Regex.IsMatch(messages[0], @"^需求\s*1\D+贪婪\s*2\D+放弃\s*0\D*$") && !messages[0].Contains('s')
                : messages[0] == "Need 1 item, greed 2 items, pass 0 items.", "result " + messages[0]);
        }
        finally
        {
            config.SetValue(null, previous);
            foreach (var (property, value) in sinks) property.SetValue(null, value);
        }
    }

    private void Inspect(IEnumerable patches)
    {
        var harmony = AssemblyLoadContext.Default.Assemblies.Single(a => a.GetName().Name == "0Harmony");
        var read = harmony.GetType("HarmonyLib.PatchProcessor")!.GetMethod("GetCurrentInstructions",
            [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
        var instruction = harmony.GetType("HarmonyLib.CodeInstruction")!;
        var operand = instruction.GetField("operand")!;
        var opcode = instruction.GetField("opcode")!;
        var methods = new HashSet<MethodBase>();
        foreach (var patch in patches)
        {
            var target = (MethodBase)patch.GetType().GetFields(Instance).Single(f => f.FieldType == typeof(MethodBase)).GetValue(patch)!;
            Verify(target.Module.Assembly == plugin && methods.Add(target), "patch ownership " + target);
            // Ignore translated literals and inserted display helpers. Preserve calls,
            // field accesses, branch targets, option indices, commands and hidden IDs.
            IEnumerable<(OpCode, object?)> Read(int limit)
            {
                foreach (var op in (IEnumerable)read.Invoke(null, [target, limit, null])!)
                {
                    var value = operand.GetValue(op);
                    if (value is MethodInfo helper && helper.Module.Assembly == kit) continue;
                    yield return ((OpCode)opcode.GetValue(op)!, value switch
                    {
                        string s when !s.StartsWith('/') && !s.StartsWith("##", StringComparison.Ordinal) => null,
                        Label[] labels => string.Join(",", labels.Select(l => l.Id)),
                        LocalBuilder local => local.LocalIndex,
                        _ => value,
                    });
                }
            }
            Verify(Read(0).SequenceEqual(Read(int.MaxValue)), "changed instructions " + target);
            if (target.Name is "DrawFulf" or "DrawRuleTable" or "DrawUserRestrictionEverywhere")
            {
                string[] roles = ["Need", "Greed", "Pass", "Nothing"];
                var labels = ((IEnumerable)read.Invoke(null, [target, int.MaxValue, null])!).Cast<object>()
                    .Select(operand.GetValue).OfType<string>().Where(s => roles.Contains(s) || roles.Any(r => dict[r] == s));
                // The second group in the table supplies hidden radio button IDs.
                string[] expected = target.Name switch
                {
                    "DrawRuleTable" => [.. roles.Select(r => dict[r]), .. roles],
                    "DrawFulf" => ["需求", "贪婪", "放弃"],
                    _ => ["贪婪", "放弃", "贪婪", "放弃"],
                };
                Verify(labels.SequenceEqual(expected), "option order and radio IDs " + target);
            }
        }
        foreach (var name in new[] { "DrawRolling", "DrawFulf", "DrawRuleTable", "ShowResult", "OnFrameworkUpdate" })
            Verify(methods.Any(m => m.Name == name), "missing " + name);
        Console.WriteLine($"PASS LazyLoot {methods.Count} methods, commands, option indices, result messages and instruction checks");
    }
}
