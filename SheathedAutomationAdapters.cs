using System.Collections;
using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class SheathedAutomationAdapters(IDalamudPluginInterface pi, IPluginLog log, Func<bool> paused) : IDisposable
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string HarmonyOwner = "local.localtoolkit.sheathed-automation";
    private static readonly string[] Supported = ["BossMod", "WrathCombo"];
    private static readonly string[] DutyNavigationHelpers =
        ["GotoHelper", "GotoInnHelper", "GotoBarracksHelper", "GotoHousingHelper", "MapHelper"];
    private static SheathedAutomationAdapters? current;
    private readonly Func<bool> isPaused = paused;
    private readonly Dictionary<string, List<TargetHarmonyPatch>> patches = new(StringComparer.Ordinal);
    private DutyBinding? duty;
    private BossBinding? boss;
    private bool dutyKnown;
    private long nextCheck;
    private long nextWarning;
    private string? issue;

    internal bool TryReadDutyActivity(out bool routeRunning, out bool navigationRunning)
    {
        routeRunning = false;
        navigationRunning = false;
        if (!dutyKnown) return false;
        if (duty == null) return true;
        try
        {
            if (duty.Plugin.GetValue(null) is not { } plugin) return false;
            var stage = Convert.ToInt32(duty.Stage.GetValue(plugin));
            var flags = Convert.ToInt32(duty.States.GetValue(plugin));
            routeRunning = IsRunningDuty(stage, flags);
            navigationRunning = !routeRunning && duty.NavigationStates.Any(state => Convert.ToInt32(state.GetValue(null)) == 1);
            return true;
        }
        catch (Exception error)
        {
            Warn(error, "暂时无法检查 AutoDuty 的运行阶段。");
            return false;
        }
    }

    // AutoDuty exposes separate route and loop flags. Paused and Stopped override either.
    internal static bool IsRunningDuty(int stage, int flags) => stage is not (0 or 7) && (flags & 4) == 0 &&
                                                               (stage == 3 || (flags & 3) != 0);

    internal string? Refresh()
    {
        var now = Environment.TickCount64;
        if (now < nextCheck) return issue;
        nextCheck = now + 2_000;
        Volatile.Write(ref current, this);

        var loaded = AppDomain.CurrentDomain.GetAssemblies().Where(assembly =>
        {
            var name = assembly.GetName().Name;
            return (name is "AutoDuty" or "BossModReborn" || Supported.Contains(name)) &&
                   pi.GetPlugin(assembly) is { IsLoaded: true };
        }).ToArray();
        var autoDuty = loaded.FirstOrDefault(assembly => assembly.GetName().Name == "AutoDuty");
        RefreshDuty(autoDuty);

        var problems = new List<string>();
        if (!dutyKnown && autoDuty != null)
            problems.Add($"AutoDuty {autoDuty.GetName().Version} 的跑本和寻路状态暂不可用。");
        foreach (var name in Supported)
        {
            var assembly = loaded.FirstOrDefault(candidate => candidate.GetName().Name == name);
            if (patches.TryGetValue(name, out var existing))
            {
                if (assembly == existing[0].Assembly) continue;
                Remove(existing);
                patches.Remove(name);
            }
            if (assembly == null) continue;
            if (!(name == "BossMod" ? BossTargetPriorityAdapter.Supports(assembly) : WrathActionTargetAdapter.Supports(assembly)))
            {
                problems.Add(name + " 版本未适配。");
                continue;
            }

            var installing = new List<TargetHarmonyPatch>();
            try
            {
                Bind(name, assembly, installing);
                foreach (var patch in installing) patch.Install();
                patches.Add(name, installing);
                log.Information("{Plugin} 的收刀暂停接口已就绪。", name);
            }
            catch (Exception error)
            {
                Remove(installing);
                problems.Add(name + " 暂停接口不可用。");
                Warn(error, "无法启用 " + name + " 的收刀暂停接口。");
            }
        }
        if (loaded.Any(assembly => assembly.GetName().Name == "BossModReborn")) problems.Add("BossModReborn 版本未适配。");
        return issue = problems.Count == 0 ? null : string.Join(" ", problems);
    }

    private void RefreshDuty(Assembly? assembly)
    {
        if (assembly == null)
        {
            duty = null;
            dutyKnown = true;
            return;
        }
        if (duty?.Type.Assembly == assembly) return;
        duty = null;
        dutyKnown = false;
        if (!AutoDutyTargetPriorityAdapter.Supports(assembly)) return;
        var type = assembly.GetType("AutoDuty.AutoDuty", throwOnError: true)!;
        var plugin = type.GetProperty("Plugin", BindingFlags.Static | BindingFlags.NonPublic);
        var stage = type.GetProperty("Stage", PrivateInstance);
        var states = type.GetProperty("States", PrivateInstance);
        if (plugin == null || stage == null || states == null) return;
        var navigationStates = new List<FieldInfo>(DutyNavigationHelpers.Length);
        const BindingFlags stateFlags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var name in DutyNavigationHelpers)
        {
            var helper = assembly.GetType("AutoDuty.Helpers." + name);
            var state = helper?.GetField("State", stateFlags) ?? helper?.BaseType?.GetField("State", stateFlags);
            if (state?.FieldType.FullName != "AutoDuty.Data.Enums+ActionState") return;
            navigationStates.Add(state);
        }
        duty = new(type, plugin, stage, states, navigationStates.ToArray());
        dutyKnown = true;
        log.Information("AutoDuty {Version} 的收刀暂停例外已就绪。", assembly.GetName().Version?.ToString() ?? "未知");
    }

    private void Bind(string name, Assembly assembly, List<TargetHarmonyPatch> list)
    {
        Type ResolveType(string qualifiedName) => assembly.GetType(qualifiedName, throwOnError: true)!;
        void Add(MethodInfo? target, string callback)
        {
            if (target == null) throw new MissingMethodException(name, callback);
            list.Add(new(target, typeof(SheathedAutomationAdapters).GetMethod(callback,
                BindingFlags.Static | BindingFlags.NonPublic)!, HarmonyOwner));
        }

        switch (name)
        {
            case "BossMod":
                var hints = ResolveType("BossMod.Interfaces.HintExecutor");
                var move = ResolveType("BossMod.MovementOverride");
                var action = ResolveType("BossMod.ActionManagerEx");
                var queue = ResolveType("BossMod.ActionQueue");
                var entry = ResolveType("BossMod.ActionQueue+Entry");
                var angle = ResolveType("BossMod.Angle");
                boss = new(Field(hints, "<movementOverride>P"), Property(move, "DesiredDirection"),
                    Property(move, "DesiredSpinDirection"), Property(move, "MisdirectionThreshold"),
                    Activator.CreateInstance(angle, [MathF.PI])!, Property(action, "AutoQueue"), Property(entry, "Manual"),
                    queue.GetField("Entries") ?? throw new MissingFieldException(queue.FullName, "Entries"));
                Add(hints.GetMethod("Execute", Type.EmptyTypes), nameof(PauseBossHints));
                Add(queue.GetMethod("FindBest"), nameof(PauseBossQueue));
                Add(action.GetMethod("ExecuteAction", PrivateInstance), nameof(PauseBossExecution));
                break;
            case "WrathCombo":
                Add(ResolveType("WrathCombo.AutoRotation.AutoRotationController").GetMethod("Run",
                    BindingFlags.Static | BindingFlags.NonPublic, Type.EmptyTypes), nameof(AllowAutomation));
                break;
        }
    }

    private static FieldInfo Field(Type type, string name) => type.GetField(name, PrivateInstance) ??
        throw new MissingFieldException(type.FullName, name);
    private static PropertyInfo Property(Type type, string name) => type.GetProperty(name) ??
        throw new MissingMemberException(type.FullName, name);

    private static bool AllowAutomation() => Volatile.Read(ref current)?.isPaused() != true;

    private static void PauseBossQueue(object __instance)
    {
        var adapter = Volatile.Read(ref current);
        if (adapter?.boss is not { } binding || !adapter.isPaused()) return;
        try
        {
            if (binding.Entries.GetValue(__instance) is not IList entries) return;
            for (var index = entries.Count - 1; index >= 0; --index)
                if (binding.Manual.GetValue(entries[index]) is false) entries.RemoveAt(index);
        }
        catch (Exception error) { adapter.Warn(error, "无法清理 BossMod 的自动技能建议。"); }
    }

    private static bool PauseBossExecution(object __instance)
    {
        var adapter = Volatile.Read(ref current);
        if (adapter?.boss is not { } binding || !adapter.isPaused()) return true;
        try { return binding.Manual.GetValue(binding.Queue.GetValue(__instance)) is true; }
        catch (Exception error) { adapter.Warn(error, "无法确认 BossMod 技能队列来源。"); return true; }
    }

    private static bool PauseBossHints(object __instance)
    {
        var adapter = Volatile.Read(ref current);
        if (adapter?.boss is not { } binding || !adapter.isPaused()) return true;
        try
        {
            var movement = binding.Movement.GetValue(__instance);
            binding.Direction.SetValue(movement, null);
            binding.Spin.SetValue(movement, null);
            binding.Misdirection.SetValue(movement, binding.NoMisdirection);
            return false;
        }
        catch (Exception error) { adapter.Warn(error, "无法暂停 BossMod 自动移动。"); return true; }
    }

    private void Remove(IEnumerable<TargetHarmonyPatch> installed)
    {
        foreach (var patch in installed)
            try { patch.Remove(); }
            catch (Exception error) { Warn(error, "无法移除收刀暂停的插件回调。"); }
    }

    private void Warn(Exception error, string message)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning) return;
        nextWarning = now + 10_000;
        log.Warning(error, message);
    }

    public void Dispose()
    {
        Interlocked.CompareExchange(ref current, null, this);
        foreach (var list in patches.Values) Remove(list);
        patches.Clear();
    }

    private sealed record DutyBinding(Type Type, PropertyInfo Plugin, PropertyInfo Stage, PropertyInfo States, FieldInfo[] NavigationStates);
    private sealed record BossBinding(FieldInfo Movement, PropertyInfo Direction, PropertyInfo Spin, PropertyInfo Misdirection,
        object NoMisdirection, PropertyInfo Queue, PropertyInfo Manual, FieldInfo Entries);
}
