using System.Collections;
using System.Reflection;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class AutoDutyTargetPriorityAdapter(IDalamudPluginInterface pi, IPluginLog log, IClientState client,
    IObjectTable objects, Func<bool> active, Func<uint, ulong, bool> useRequiredAction) : IDisposable
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string RouteName = "(363) The Lost City of Amdapor.json";
    private const uint Wamoura = 2702;
    private const int TargetIndex = 19;
    private static readonly Guid[] SupportedAutoDuty =
        [new("535409d9-5f4b-460e-8aff-aec383c4a082"), new("d63b06c6-1116-4187-baac-803cb91fb99d"),
         new("7eee2b75-5232-402d-b9e3-8211c040f041")];
    private static AutoDutyTargetPriorityAdapter? current;

    private readonly IObjectTable objectTable = objects;
    private readonly Func<uint, ulong, bool> execute = useRequiredAction;
    private Binding? binding;
    private object? selectedStep;
    private ulong selectedTarget;
    private long nextCheck;
    private long nextWarning;

    internal string? Hold()
    {
        if (binding is { } installed && pi.GetPlugin(installed.Target.DeclaringType!.Assembly) is { IsLoaded: true })
        {
            Volatile.Write(ref current, this);
            return null;
        }

        var now = Environment.TickCount64;
        if (now < nextCheck)
            return null;
        nextCheck = now + 2_000;

        try
        {
            Release();
            RemovePatch();
            if (client.TerritoryType != 363)
                return null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "AutoDuty" || pi.GetPlugin(assembly) is not { IsLoaded: true })
                    continue;
                if (!Supports(assembly))
                    return "当前 AutoDuty 版本尚未验证腐坏遗迹开怪步骤。";

                var candidate = new Binding(assembly);
                candidate.Install();
                binding = candidate;
                Volatile.Write(ref current, this);
                return null;
            }
        }
        catch (Exception error)
        {
            Warn(error);
            return "暂时无法协调腐坏遗迹的 AutoDuty 开怪步骤。";
        }

        return null;
    }

    internal void Release()
    {
        Interlocked.CompareExchange(ref current, null, this);
        selectedStep = null;
        selectedTarget = 0;
    }

    internal static bool Supports(Assembly assembly) => assembly.GetName().Name == "AutoDuty" &&
        SupportedAutoDuty.Contains(assembly.ManifestModule.ModuleVersionId);

    private static bool CaptureRouteTarget(object __instance, ref bool __result)
    {
        var adapter = Volatile.Read(ref current);
        if (adapter == null)
            return true;
        try
        {
            var binding = adapter.binding;
            if (binding == null || !adapter.TryGetStep(binding, out var route, out var index) || index != TargetIndex ||
                binding.TargetDataId.GetValue(__instance) is not "2702" ||
                binding.TargetObject.GetValue(__instance) is not IGameObject target || !ValidTarget(target))
                return true;

            // AutoDuty has already resolved this target through its own route lookup.
            adapter.selectedStep = route[TargetIndex];
            adapter.selectedTarget = target.GameObjectId;
            __result = true;
            return false;
        }
        catch (Exception error)
        {
            adapter.Warn(error);
            return true;
        }
    }

    private static bool SubmitRouteAction(object __instance)
    {
        var adapter = Volatile.Read(ref current);
        if (adapter == null)
            return true;
        var ownsCommand = false;
        try
        {
            var binding = adapter.binding;
            if (binding == null || !adapter.TryGetStep(binding, out var route, out var index) ||
                !ReferenceEquals(binding.ChatAction.GetValue(__instance), route[index]))
                return true;

            var actionId = index switch
            {
                22 when binding.Matches(route[index], "ChatCommand", "/ac Addle") => 7560u,
                23 when binding.Matches(route[index], "ChatCommand", "/ac \"Foot Graze\"") => 7553u,
                24 when binding.Matches(route[index], "ChatCommand", "/ac Provoke") => 7533u,
                25 when binding.Matches(route[index], "ChatCommand", "/ac Repose") => 16560u,
                28 when binding.Matches(route[index], "ChatCommand", "/ac Feint") => 7549u,
                _ => 0u,
            };
            if (actionId == 0)
                return true;

            ownsCommand = true;
            if (ReferenceEquals(adapter.selectedStep, route[TargetIndex]) && adapter.selectedTarget != 0 &&
                adapter.objectTable.SearchById(adapter.selectedTarget) is { } target && ValidTarget(target))
                adapter.execute(actionId, target.GameObjectId);
            return false;
        }
        catch (Exception error)
        {
            adapter.Warn(error);
            return !ownsCommand;
        }
    }

    private bool TryGetStep(Binding binding, out IList route, out int index)
    {
        route = Array.Empty<object>();
        index = -1;
        if (client.TerritoryType != 363 || !active() || binding.Plugin.GetValue(null) is not { } plugin ||
            binding.PathFile.GetValue(plugin) is not string file ||
            !string.Equals(Path.GetFileName(file), RouteName, StringComparison.OrdinalIgnoreCase) ||
            binding.Actions.GetValue(plugin) is not IList loadedRoute || loadedRoute.Count <= 28 ||
            binding.Index.GetValue(plugin) is not int stepIndex || stepIndex < 0 || stepIndex >= loadedRoute.Count ||
            !ReferenceEquals(binding.PathAction.GetValue(plugin), loadedRoute[stepIndex]) ||
            !binding.Matches(loadedRoute[TargetIndex], "Target", "2702"))
            return false;

        route = loadedRoute;
        index = stepIndex;
        return true;
    }

    private static bool ValidTarget(IGameObject target) =>
        target is IBattleNpc { BaseId: Wamoura, IsTargetable: true, IsDead: false };

    private void RemovePatch()
    {
        binding?.Remove();
        binding = null;
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "AutoDuty 腐坏遗迹开怪步骤处理失败。");
    }

    public void Dispose()
    {
        Release();
        try { RemovePatch(); }
        catch (Exception error) { Warn(error); }
    }

    private sealed class Binding
    {
        private static readonly MethodInfo TargetPrefix = typeof(AutoDutyTargetPriorityAdapter).GetMethod(
            nameof(CaptureRouteTarget), BindingFlags.Static | BindingFlags.NonPublic)!;
        private static readonly MethodInfo ChatPrefix = typeof(AutoDutyTargetPriorityAdapter).GetMethod(
            nameof(SubmitRouteAction), BindingFlags.Static | BindingFlags.NonPublic)!;
        internal readonly MethodInfo Target;
        internal readonly FieldInfo TargetDataId, TargetObject, ChatAction, PathFile, PathAction, Index;
        internal readonly PropertyInfo Plugin, Actions;
        private readonly MethodInfo chat, patch, unpatch;
        private readonly object harmony;
        private readonly Type harmonyMethod;
        private readonly PropertyInfo name, arguments;

        internal Binding(Assembly assembly)
        {
            var pluginType = assembly.GetType("AutoDuty.AutoDuty", throwOnError: true)!;
            var manager = assembly.GetType("AutoDuty.Managers.ActionsManager", throwOnError: true)!;
            var targetDelegate = manager.GetNestedType("<>c__DisplayClass33_0", BindingFlags.NonPublic)!;
            var chatDelegate = manager.GetNestedType("<>c__DisplayClass19_0", BindingFlags.NonPublic)!;
            Target = targetDelegate.GetMethod("<Target>b__1", Instance)!;
            chat = chatDelegate.GetMethod("<ChatCommand>b__0", Instance)!;
            TargetDataId = targetDelegate.GetField("objectDataId", Instance)!;
            TargetObject = targetDelegate.GetField("gameObject", Instance)!;
            ChatAction = chatDelegate.GetField("action", Instance)!;
            Plugin = pluginType.GetProperty("Plugin", BindingFlags.Static | BindingFlags.NonPublic)!;
            Actions = pluginType.GetProperty("Actions", Instance)!;
            PathFile = pluginType.GetField("pathFile", Instance)!;
            PathAction = pluginType.GetField("pathAction", Instance)!;
            Index = pluginType.GetField("indexer", Instance)!;
            name = ChatAction.FieldType.GetProperty("Name", Instance)!;
            arguments = ChatAction.FieldType.GetProperty("Arguments", Instance)!;

            var harmonyAssembly = BossTargetPriorityAdapter.LoadVerifiedHarmony();
            var harmonyType = harmonyAssembly.GetType("HarmonyLib.Harmony", throwOnError: true)!;
            harmonyMethod = harmonyAssembly.GetType("HarmonyLib.HarmonyMethod", throwOnError: true)!;
            harmony = Activator.CreateInstance(harmonyType, "local.localtoolkit.autoduty-required-target")!;
            patch = harmonyType.GetMethod("Patch", [typeof(MethodBase), harmonyMethod, harmonyMethod, harmonyMethod, harmonyMethod])!;
            unpatch = harmonyType.GetMethod("Unpatch", [typeof(MethodBase), typeof(MethodInfo)])!;
        }

        internal bool Matches(object? step, string expectedName, string expectedArgument) => step != null &&
            Equals(name.GetValue(step), expectedName) && arguments.GetValue(step) is List<string> { Count: 1 } args &&
            string.Equals(args[0], expectedArgument, StringComparison.Ordinal);

        internal void Install()
        {
            try
            {
                patch.Invoke(harmony, [Target, Activator.CreateInstance(harmonyMethod, TargetPrefix), null, null, null]);
                patch.Invoke(harmony, [chat, Activator.CreateInstance(harmonyMethod, ChatPrefix), null, null, null]);
            }
            catch
            {
                Remove();
                throw;
            }
        }

        internal void Remove()
        {
            try { unpatch.Invoke(harmony, [chat, ChatPrefix]); }
            finally { unpatch.Invoke(harmony, [Target, TargetPrefix]); }
        }
    }
}
