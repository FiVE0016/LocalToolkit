using System.Reflection;
using System.Runtime.Loader;
using LocalToolkit;

// Offline check only. Never call into a plugin, edit installed files or learn new hashes at runtime.
// Pass a Dalamud runtime directory followed by one or more plugin DLL paths.
if (args.Length < 2) throw new ArgumentException("Expected <hooks-directory> <plugin.dll> [...]");
var paths = args.Select(Path.GetFullPath).ToArray();
var roots = paths.Skip(1).Select(path => Path.GetDirectoryName(path)!).Prepend(paths[0]).ToArray();
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    foreach (var root in roots)
    {
        var path = Path.Combine(root, name.Name + ".dll");
        if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
    }
    return null;
};
const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                         BindingFlags.Static | BindingFlags.Instance;
int checkedCount = 0, contractCount = 0, failures = 0;
foreach (var file in paths.Skip(1))
{
    var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(file);
    Console.WriteLine($"# {assembly.GetName().Name} {assembly.GetName().Version} {assembly.ManifestModule.ModuleVersionId}");
    void Probe(string name, params string[] methods)
    {
        foreach (var entry in methods)
        {
            try
            {
                var parts = entry.Split('/');
                var method = assembly.GetType(name, true)!.GetMethods(all).Single(m => m.Name == parts[0] &&
                    (parts.Length == 1 || m.GetParameters().Length == int.Parse(parts[1])) &&
                    (parts.Length < 3 || m.GetParameters()[0].ParameterType.FullName == parts[2]));
                var fingerprint = PluginCompatibility.Fingerprint(method);
                var match = PluginCompatibility.MatchesMethods(assembly, method);
                if (!match) failures++;
                Console.WriteLine($"{(match ? "OK" : "NEW")} {fingerprint} {name}.{method.Name}");
                checkedCount++;
            }
            catch (Exception ex)
            {
                ++failures;
                Console.Error.WriteLine($"ERROR {name}.{entry} {ex.GetBaseException().Message}");
            }
        }
    }

    switch (assembly.GetName().Name)
    {
        case "BossMod.Autorotation":
            Probe("BossMod.Autorotation.MiscAI.AutoTarget", "Execute/4");
            break;
        case "BossMod":
            Probe("BossMod.Interfaces.HintExecutor", "Execute/0", "SetTarget/2");
            Probe("BossMod.ActionQueue", "FindBest", "Push/11");
            Probe("BossMod.ActionManagerEx", "ExecuteAction/3", "get_AutoQueue");
            Probe("BossMod.Services.TickService", "Update/0");
            Probe("BossMod.Autorotation.RotationModuleManager", "Update/3", "ResolveTargetOverride/2");
            Probe("BossMod.ActorState", "Find/1");
            Probe("BossMod.AIHints", "GoalSingleTarget/6/BossMod.Actor", "GoalSingleTarget/5/BossMod.WPos", "Clear/0");
            Probe("BossMod.AIHints", "GoalSingleTarget/5/BossMod.Actor", "GoalAOECircle/1", "GoalAOECone/3",
                "GoalAOERect/4", "GoalCombined/3");
            Probe("BossMod.AIHints+GoalList", assembly.GetType("BossMod.GoalFn") == null ? "Add/1" : "Add/1/BossMod.GoalFn");
            Probe("BossMod.ActionQueue+Entry", "get_Manual");
            Probe("BossMod.MovementOverride", "set_DesiredDirection", "set_DesiredSpinDirection", "set_MisdirectionThreshold");
            break;
        case "WrathCombo":
            const string controller = "WrathCombo.AutoRotation.AutoRotationController";
            Probe("WrathCombo.Services.IPC.Search", "UpdateActiveJobPresets/0");
            Probe("WrathCombo.Window.Functions.Presets", "get_GetJobAutorots/0");
            Probe("WrathCombo.Core.ActionReplacer", "UpdateFilteredCombos/0", "GetAdjustedActionDetour/2");
            Probe(controller + "+AutoRotationHelper", "InvokeCombo/4");
            Probe("WrathCombo.Core.Configuration", "get_CustomIntValues/0");
            Probe("WrathCombo.Combos.PvP.MNKPvP+MNKPvP_Burst", "Invoke/1/System.UInt32");
            Probe("WrathCombo.Native.CustomActionHelper", "OneButtonRotationChecker/3", "GetActionId/1", "CustomActionEnabled/1");
            Probe("WrathCombo.Core.ActionReplacer", "GetAdjustedAction/1/System.UInt32", "get_ActionReplacingEnabled",
                "OriginalHook/1/System.UInt32");
            Probe("WrathCombo.CustomComboNS.Functions.CustomComboFunctions",
                "get_OverrideTarget", "set_OverrideTarget", "get_CurrentTarget");
            Probe("WrathCombo.Services.IPC.Helper", "get_IPCEnabled");
            Probe("WrathCombo.Services.IPC.Leasing", "SuspendLeases");
            Probe("WrathCombo.Data.ActionWatching", "UseActionDetour", "CheckForChangedTarget/3");
            Probe(controller, "Run/0", "ProcessAutoActions/3");
            Probe(controller + "+AutoRotationHelper", "ExecuteST", "ExecuteAoE");
            Probe(controller + "+DPSTargeting", "Query/1", "get_BaseSelection");
            Probe("WrathCombo.AutoRotation.AutoRotationConfigIPCWrapper", "get_DPSRotationMode");
            Probe("WrathCombo.CustomComboNS.Functions.CustomComboFunctions",
                "NumberOfEnemiesInRange/3", "ActionReady/3", "IsInLineOfSight/1", "IsEnabled/1/WrathCombo.Combos.Preset");
            Probe("WrathCombo.Extensions.StatusExtensions", "get_IsInvincible/1/Dalamud.Game.ClientState.Objects.Types.IBattleChara");
            try
            {
                foreach (var (name, match) in WrathPositionalContract.Check(file))
                {
                    Console.WriteLine($"{(match ? "OK" : "NEW")} contract {name}");
                    contractCount++;
                    if (!match) failures++;
                }
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"ERROR WrathCombo positional contract {ex.GetBaseException().Message}");
            }
            break;
        case "AutoDuty":
            const string manager = "AutoDuty.Managers.ActionsManager";
            Probe(manager + "+<>c__DisplayClass33_0", "<Target>b__1");
            Probe(manager + "+<>c__DisplayClass19_0", "<ChatCommand>b__0");
            Probe(manager, "TargetCheck/1");
            break;
        default: throw new NotSupportedException(Path.GetFileName(file));
    }
}
Console.WriteLine($"# {checkedCount} methods, {contractCount} contracts, {failures} differences or errors");
return failures == 0 && checkedCount > 0 ? 0 : 1;
