using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class WrathIpcStatus : IDisposable
{
    private static readonly Guid OlderModule = new("aaab1449-c95d-4e8d-8b63-84f3c3061585");
    private static readonly MethodInfo Prefix = typeof(WrathIpcStatus).GetMethod(nameof(ReadCachedStatus),
        BindingFlags.Static | BindingFlags.NonPublic)!;
    private static Session? patchedSession;

    private readonly DailyStartup daily;
    private readonly IDalamudPluginInterface pi;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private Session? session;
    private long nextProbe;
    private long nextWarning;
    private volatile bool disposed;

    internal WrathIpcStatus(DailyStartup daily, IDalamudPluginInterface pi, IFramework framework, IPluginLog log)
    {
        this.daily = daily;
        this.pi = pi;
        this.framework = framework;
        this.log = log;
        framework.Update += Update;
    }

    internal WrathIpcAvailability Availability =>
        !disposed && Volatile.Read(ref patchedSession) is { Patch.Installed: true } current &&
        ReferenceEquals(current, session) && IsActive(current) ? current.Cache.Status : WrathIpcAvailability.Unavailable;

    private void Update(IFramework _)
    {
        if (disposed || !daily.Ready)
            return;
        var now = Environment.TickCount64;
        try
        {
            if (now >= nextProbe)
            {
                nextProbe = now + 2_000;
                if (session is { } existing && !IsActive(existing))
                    Detach();
                if (session == null)
                    Attach();
            }
            if (session is { } current)
                Publish(current, now);
        }
        catch (Exception error)
        {
            if (now >= nextWarning)
            {
                nextWarning = now + 30_000;
                log.Warning(error, "[Wrath IPC 后台状态] 暂时无法协调状态检查。");
            }
        }
    }

    private bool IsActive(Session current)
    {
        try
        {
            return pi.GetPlugin(current.Assembly) is { IsLoaded: true } &&
                ReferenceEquals(current.Helper, current.Bindings.ReadHelper());
        }
        catch (Exception) { return false; } // Provider is being unloaded or replaced.
    }

    private void Attach()
    {
        // A change to the combat detour does not change the IPC status contract.
        var assembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(candidate =>
            candidate.GetName().Name == "WrathCombo" && pi.GetPlugin(candidate) is { IsLoaded: true });
        if (assembly == null)
            return;

        var bindings = Bindings.Create(assembly);
        if (bindings.ReadHelper() is not { } helper || bindings.Client.GetValue(helper) is not HttpClient client ||
            bindings.Leasing.GetValue(helper) is not { } leasing)
            return;
        var cached = (bool?)bindings.Enabled.GetValue(helper);
        var cache = new WrathIpcStatusCache(token => FetchAsync(client, bindings.Endpoint, token), cached);
        var patch = new TargetHarmonyPatch(bindings.Getter, Prefix, "local.localtoolkit.wrath-ipc-status");
        try { patch.Install(); }
        catch { cache.Dispose(); throw; }

        session = new(assembly, bindings, helper, leasing, cache, patch);
        Volatile.Write(ref patchedSession, session);
        log.Information("[Wrath IPC 后台状态] 已启用后台刷新，游戏线程读取缓存。");
    }

    private void Publish(Session current, long now)
    {
        if (current.Cache.Tick(now) is { } result)
        {
            current.Bindings.Enabled.SetValue(current.Helper, result.Enabled);
            if (result.Failure == null)
            {
                current.Failed = false;
                current.SuspendPending = !result.Enabled;
                log.Information("[Wrath IPC 后台状态] 检查成功，IPC {Status}，后台耗时 {Duration} ms。",
                    result.Enabled ? "可用" : "已禁用", result.ElapsedMilliseconds);
            }
            else if (!current.Failed)
            {
                current.Failed = true;
                log.Warning("[Wrath IPC 后台状态] 后台检查失败，IPC {Status}，后台耗时 {Duration} ms。{Reason}",
                    result.Enabled ? "可用" : "仍禁用", result.ElapsedMilliseconds, result.Failure.GetBaseException().Message);
            }
        }

        if (current.SuspendPending && now >= current.NextSuspend)
        {
            current.NextSuspend = now + 60_000;
            // Wrath revokes leases and can invoke partner callbacks here. Keep this on the framework thread.
            current.Bindings.SuspendLeases.Invoke(current.Leasing, [null]);
            current.SuspendPending = false;
        }
    }

    private static async Task<bool> FetchAsync(HttpClient client, string endpoint, CancellationToken token)
    {
        using var response = await client.GetAsync(endpoint, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return body.Trim().StartsWith("enabled", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReadCachedStatus(object __instance, ref bool __result)
    {
        var current = Volatile.Read(ref patchedSession);
        if (current == null)
            return true;
        __result = ReferenceEquals(__instance, current.Helper) && current.Cache.Status == WrathIpcAvailability.Enabled;
        return false;
    }

    private void Detach()
    {
        var former = session;
        if (former == null)
            return;
        session = null;
        former.Cache.Dispose();
        try { former.Patch.Remove(); }
        catch (Exception error) { log.Warning(error, "[Wrath IPC 后台状态] 无法移除状态读取补丁。"); }
        finally { Interlocked.CompareExchange(ref patchedSession, null, former); }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        framework.Update -= Update;
        if (framework.IsInFrameworkUpdateThread || framework.IsFrameworkUnloading)
            Detach();
        else
            _ = framework.RunOnFrameworkThread(Detach);
    }

    private sealed record Session(Assembly Assembly, Bindings Bindings, object Helper, object Leasing,
        WrathIpcStatusCache Cache, TargetHarmonyPatch Patch)
    {
        internal bool Failed;
        internal bool SuspendPending;
        internal long NextSuspend;
    }

    private sealed record Bindings(MethodInfo Getter, FieldInfo Plugin, FieldInfo Provider, FieldInfo Helper,
        FieldInfo Client, FieldInfo Enabled, FieldInfo Leasing, MethodInfo SuspendLeases, string Endpoint)
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const string VerifiedEndpoint = "https://raw.githubusercontent.com/PunishXIV/WrathCombo/main/res/ipc_status.txt";

        internal static Bindings Create(Assembly assembly)
        {
            const string Root = "WrathCombo.Services.IPC.";
            var plugin = assembly.GetType("WrathCombo.WrathCombo", throwOnError: true)!;
            var provider = assembly.GetType(Root + "Provider", throwOnError: true)!;
            var helper = assembly.GetType(Root + "Helper", throwOnError: true)!;
            var leasing = assembly.GetType(Root + "Leasing", throwOnError: true)!;
            var getter = helper.GetProperty("IPCEnabled", Instance)?.GetMethod;
            var length = getter?.GetMethodBody()?.GetILAsByteArray()?.Length;
            if (assembly.GetName().Name != "WrathCombo" || getter?.ReturnType != typeof(bool) ||
                (length != 202 && !(assembly.ManifestModule.ModuleVersionId == OlderModule && length == 370)) ||
                helper.GetField("IPCStatusEndpoint", Static)?.GetRawConstantValue() is not string endpoint ||
                endpoint != VerifiedEndpoint)
                throw new InvalidOperationException("WrathCombo IPC 状态方法与已验证版本不一致。");

            var suspend = leasing.GetMethods(Instance).Single(method => method.Name == "SuspendLeases");
            var parameters = suspend.GetParameters();
            if ((!WrathActionTargetAdapter.KnownModule(assembly) &&
                 !PluginCompatibility.MatchesMethods(assembly, getter, suspend)) ||
                suspend.ReturnType != typeof(void) || parameters.Length != 1 ||
                Nullable.GetUnderlyingType(parameters[0].ParameterType)?.FullName != "WrathCombo.API.Enum.CancellationReason")
                throw new InvalidOperationException("WrathCombo 租约暂停接口与已验证版本不一致。");

            return new(getter, Field(plugin, "P", plugin, Static), Field(plugin, "IPC", provider, Instance),
                Field(provider, "Helper", helper, Instance), Field(helper, "_httpClient", typeof(HttpClient), Instance),
                Field(helper, "_ipcEnabled", typeof(bool?), Instance), Field(helper, "_leasing", leasing, Instance),
                suspend, endpoint);
        }

        private static FieldInfo Field(Type owner, string name, Type type, BindingFlags flags) =>
            owner.GetField(name, flags) is { } field && field.FieldType == type ? field
                : throw new InvalidOperationException($"WrathCombo 的 {owner.Name}.{name} 与已验证版本不一致。");

        internal object? ReadHelper() => Plugin.GetValue(null) is { } plugin && Provider.GetValue(plugin) is { } provider
            ? Helper.GetValue(provider) : null;
    }
}
