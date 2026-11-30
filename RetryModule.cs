using System.Collections;
using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

public sealed class RetryModule : IDisposable
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const long CheckInterval = 30_000;
    private const long MaximumCooldown = 900_000;

    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly IFramework framework;
    private readonly Action<bool>? saveAutomatic;
    private readonly RepositoryApi? api;
    private readonly Dictionary<string, (int Failures, long RetryAfter)> cooldowns = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool enabled;
    private int disposed;
    private long nextCheck;
    private int attempts;
    private volatile string last = "尚未检查";
    private volatile string? settingsError;
    private PendingRetry? pending;

    public RetryModule(IChatGui chat, IPluginLog log, IFramework framework,
        bool autoRetryEnabled = false, Action<bool>? saveAutomatic = null)
    {
        this.chat = chat;
        this.log = log;
        this.framework = framework;
        this.saveAutomatic = saveAutomatic;
        enabled = autoRetryEnabled;
        try
        {
            api = ResolveApi();
        }
        catch (Exception ex)
        {
            log.Warning(ex, "LocalToolkit: 无法绑定卫月仓库接口");
        }
        framework.Update += OnUpdate;
        if (api == null)
            log.Warning("LocalToolkit: 当前卫月版本缺少仓库重试所需的接口");
    }

    internal bool AutoRetryEnabled => enabled;
    internal string StatusText => $"{settingsError}本次已尝试 {Volatile.Read(ref attempts)} 次。{LastResult}";

    private string LastResult => api == null ? "当前卫月版本的仓库接口不可用" : last;

    internal void ConfigureAutomaticRetry(bool value) => OnFramework(() => SetAutomaticRetry(value));

    internal void RequestRetry() => OnFramework(RetryNow);

    private static RepositoryApi? ResolveApi()
    {
        var assembly = typeof(IDalamudPluginInterface).Assembly;
        var manager = assembly.GetType("Dalamud.Plugin.Internal.PluginManager");
        var service = assembly.GetType("Dalamud.Service`1");
        var repository = assembly.GetType("Dalamud.Plugin.Internal.Types.PluginRepository");
        if (manager == null || service == null || repository == null)
            return null;

        var getManager = service.MakeGenericType(manager).GetMethod("GetNullable", StaticMembers);
        var repos = manager.GetProperty("Repos", InstanceMembers);
        var state = repository.GetProperty("State", InstanceMembers);
        var url = repository.GetProperty("PluginMasterUrl", InstanceMembers);
        var wait = manager.GetMethod("WaitForReposAsync", InstanceMembers, Type.EmptyTypes);
        var reload = manager.GetMethod("ReloadRepoAsync", InstanceMembers, [repository]);
        if (getManager == null || repos == null || state == null || url == null || wait == null || reload == null)
            return null;
        var parameters = getManager.GetParameters();
        if (parameters.Length != 1 || !parameters[0].ParameterType.IsEnum ||
            !Enum.TryParse(parameters[0].ParameterType, "None", out var noThrow))
            return null;

        return new RepositoryApi(getManager, noThrow!, repos, state, url, wait, reload);
    }

    private void OnUpdate(IFramework _)
    {
        if (Volatile.Read(ref disposed) != 0)
            return;
        if (pending is { Work.IsCompleted: true } completed)
            Finish(completed);

        var now = Environment.TickCount64;
        if (enabled && api != null && pending == null && now >= nextCheck)
            Check(now, manual: false);
    }

    private void Check(long now, bool manual)
    {
        nextCheck = now + CheckInterval;
        try
        {
            if (api == null)
            {
                last = "当前卫月版本的仓库接口不可用";
            }
            else if (pending != null)
            {
                last = "已有仓库重试正在进行";
            }
            else if (api.GetManager.Invoke(null, [api.NoThrow]) is not { } manager)
            {
                last = "卫月仓库管理器尚未就绪";
            }
            else if (api.Wait.Invoke(manager, null) is not Task refresh || !refresh.IsCompleted)
            {
                last = "卫月正在刷新仓库";
            }
            else if (api.Repos.GetValue(manager) is not IEnumerable repos)
            {
                last = "未能读取卫月仓库列表";
            }
            else
            {
                StartFirstAvailableRetry(manager, repos, api, now, manual);
            }
        }
        catch (Exception ex)
        {
            last = "检查仓库时出错，详情见日志";
            log.Warning(ex, "LocalToolkit: 检查仓库重试状态失败");
        }
    }

    private void StartFirstAvailableRetry(object manager, IEnumerable repositories, RepositoryApi binding, long now, bool manual)
    {
        var hasFailure = false;
        foreach (var repository in repositories)
        {
            if (repository == null)
                continue;
            var address = binding.Url.GetValue(repository) as string;
            if (string.IsNullOrEmpty(address))
                continue;
            if (binding.State.GetValue(repository)?.ToString() != "Fail")
            {
                cooldowns.Remove(address);
                continue;
            }

            hasFailure = true;
            if (!manual && cooldowns.TryGetValue(address, out var cooldown) && now < cooldown.RetryAfter)
                continue;

            if (binding.Reload.Invoke(manager, [repository]) is not Task work)
                throw new InvalidOperationException("卫月没有返回仓库刷新任务。");

            var name = Uri.TryCreate(address, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
                ? uri.Host
                : "仓库";
            attempts++;
            last = $"正在重试 {name}";
            pending = new PendingRetry(work, repository, address, name, binding.State);
            return;
        }

        last = hasFailure ? "失败仓库暂处于重试等待期" : "没有需要重试的仓库";
    }

    private void Finish(PendingRetry completed)
    {
        pending = null;
        try
        {
            completed.Work.GetAwaiter().GetResult();
            var result = completed.State.GetValue(completed.Repository)?.ToString();
            if (result == "Success")
            {
                cooldowns.Remove(completed.Address);
                last = $"{completed.Name} 已恢复";
                log.Information("LocalToolkit: 仓库 {Host} 已恢复", completed.Name);
                return;
            }

            RecordFailure(completed, $"{completed.Name} 重试结束，仓库状态为 {result ?? "未知"}");
        }
        catch (Exception ex)
        {
            RecordFailure(completed, $"{completed.Name} 重试失败，详情见日志");
            log.Warning(ex, "LocalToolkit: 仓库重试失败");
        }
    }

    private void RecordFailure(PendingRetry completed, string message)
    {
        int failures = Math.Min(6, cooldowns.GetValueOrDefault(completed.Address).Failures + 1);
        var cooldown = Math.Min(MaximumCooldown, CheckInterval << failures);
        cooldowns[completed.Address] = (failures, Environment.TickCount64 + cooldown);
        last = message;
        log.Information("LocalToolkit: {Result}；下次自动重试最早在 {Seconds} 秒后", last, cooldown / 1000);
    }

    private bool SetAutomaticRetry(bool value)
    {
        if (value == enabled)
        {
            if (value)
                nextCheck = 0;
            return true;
        }
        try
        {
            saveAutomatic?.Invoke(value);
        }
        catch (Exception ex)
        {
            settingsError = "保存仓库自动重试设置失败，请查看卫月日志。";
            log.Warning(ex, "LocalToolkit: 保存仓库自动重试设置失败");
            return false;
        }

        settingsError = null;
        nextCheck = 0;
        enabled = value;
        return true;
    }

    private void RetryNow()
    {
        if (pending is { Work.IsCompleted: true } completed)
            Finish(completed);
        Check(Environment.TickCount64, manual: true);
    }

    private void OnFramework(Action action)
    {
        if (Volatile.Read(ref disposed) != 0 || framework.IsFrameworkUnloading)
            return;
        _ = framework.RunOnFrameworkThread(() =>
        {
            if (Volatile.Read(ref disposed) == 0)
                action();
        });
    }

    public void OnCommand(string _, string args) => OnFramework(() => HandleCommand(args));

    private void HandleCommand(string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "on":
                if (!SetAutomaticRetry(true))
                {
                    chat.PrintError($"LocalToolkit: {settingsError}");
                    break;
                }
                chat.Print(api == null ? "LocalToolkit: 当前卫月版本的仓库接口不可用" : "LocalToolkit: 仓库自动重试已开启");
                break;
            case "off":
                if (!SetAutomaticRetry(false))
                {
                    chat.PrintError($"LocalToolkit: {settingsError}");
                    break;
                }
                chat.Print("LocalToolkit: 仓库自动重试已暂停");
                break;
            case "now":
                RetryNow();
                chat.Print($"LocalToolkit: {LastResult}");
                break;
            case "status":
            case "":
                chat.Print($"LocalToolkit: 自动重试{(enabled ? "开启" : "关闭")}。{StatusText}");
                break;
            default:
                chat.Print("LocalToolkit: /repoauto [on|off|now|status]");
                break;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        framework.Update -= OnUpdate;
        if (pending is { Work: var work })
        {
            _ = work.ContinueWith(
                completed => { _ = completed.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private sealed record RepositoryApi(MethodInfo GetManager, object NoThrow, PropertyInfo Repos, PropertyInfo State,
        PropertyInfo Url, MethodInfo Wait, MethodInfo Reload);

    private sealed record PendingRetry(Task Work, object Repository, string Address, string Name, PropertyInfo State);
}
