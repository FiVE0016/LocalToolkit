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
    private static SheathedAutomationAdapters? current;
    private readonly Func<bool> isPaused = paused;
    private readonly Dictionary<string, List<TargetHarmonyPatch>> patches = new(StringComparer.Ordinal);
    private DutyActivity? duty;
    private BossBinding? boss;
    private bool dutyKnown;
    private long nextCheck;
    private long nextWarning;
    private string? issue;

    internal IFramework? DutyFramework { get; init; }

    internal bool TryReadDutyActivity(out bool routeRunning, out bool navigationRunning)
    {
        routeRunning = false;
        navigationRunning = false;
        if (!dutyKnown) return false;
        if (duty == null) return true;
        try
        {
            var activity = duty.Read(DutyFramework?.LastUpdateUTC ?? default);
            routeRunning = activity == DutyActivity.State.Route;
            navigationRunning = activity == DutyActivity.State.Navigation;
            return activity != DutyActivity.State.Unknown;
        }
        catch (Exception error)
        {
            Warn(error, "暂时无法检查 AutoDuty 的运行阶段。");
            return false;
        }
    }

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
        if (autoDuty != null && (!dutyKnown || duty is { Complete: false }))
            problems.Add("AutoDuty 状态接口不完整，无法判断时暂不暂停或接管移动。");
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
                problems.Add(name + " 收刀暂停接口不匹配，其他插件独立运行。");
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
        if (duty?.Assembly == assembly) return;
        duty = null;
        dutyKnown = false;
        try
        {
            duty = new DutyActivity(assembly, pi, Warn);
            dutyKnown = true;
            log.Information("AutoDuty {Version} 收刀例外使用公开状态接口，暂停与移动补充检测完整 {Complete}。",
                assembly.GetName().Version?.ToString() ?? "未知", duty.Complete);
        }
        catch (Exception error) { Warn(error, "暂时无法连接 AutoDuty 状态接口。"); }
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
                var executeHints = hints.GetMethod("Execute", Type.EmptyTypes);
                var best = queue.GetMethod("FindBest");
                var executeAction = action.GetMethod("ExecuteAction", PrivateInstance);
                var binding = new BossBinding(Field(hints, "<movementOverride>P"), Property(move, "DesiredDirection"),
                    Property(move, "DesiredSpinDirection"), Property(move, "MisdirectionThreshold"),
                    Activator.CreateInstance(angle, [MathF.PI])!, Property(action, "AutoQueue"), Property(entry, "Manual"),
                    queue.GetField("Entries") ?? throw new MissingFieldException(queue.FullName, "Entries"));
                if (!BossTargetPriorityAdapter.KnownModule(assembly) &&
                    (!PluginCompatibility.MatchesMethods(assembly, executeHints!, best!, executeAction!,
                         binding.Direction.SetMethod!, binding.Spin.SetMethod!, binding.Misdirection.SetMethod!,
                         binding.Queue.GetMethod!, binding.Manual.GetMethod!) ||
                     binding.Queue.PropertyType != entry || binding.Manual.PropertyType != typeof(bool) ||
                     binding.Entries.FieldType != typeof(List<>).MakeGenericType(entry) ||
                     !binding.Movement.FieldType.IsAssignableFrom(move)))
                    throw new InvalidOperationException("BossMod 的移动或技能队列接口发生变化。");
                boss = binding;
                Add(executeHints, nameof(PauseBossHints));
                Add(best, nameof(PauseBossQueue));
                Add(executeAction, nameof(PauseBossExecution));
                break;
            case "WrathCombo":
                var run = ResolveType("WrathCombo.AutoRotation.AutoRotationController").GetMethod("Run",
                    BindingFlags.Static | BindingFlags.NonPublic, Type.EmptyTypes);
                if (!WrathActionTargetAdapter.KnownModule(assembly) &&
                    !PluginCompatibility.MatchesMethods(assembly, run!))
                    throw new InvalidOperationException("WrathCombo 的自动循环入口发生变化。");
                Add(run, nameof(AllowAutomation));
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
        duty = null;
        dutyKnown = false;
        foreach (var list in patches.Values) Remove(list);
        patches.Clear();
    }

    private sealed record BossBinding(FieldInfo Movement, PropertyInfo Direction, PropertyInfo Spin, PropertyInfo Misdirection,
        object NoMisdirection, PropertyInfo Queue, PropertyInfo Manual, FieldInfo Entries);
}
