using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit.WinMan;

internal sealed partial class WindowManagerModule
{
    private const int MemberRestoreMinWaitSeconds = 3;
    private const int MemberRestoreMaxWaitSeconds = 60;
    private static readonly TimeSpan UnloadedPluginGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RenderRetryDelay = TimeSpan.FromSeconds(5);
    private readonly Dictionary<string, DateTime> unloadedPluginsSince = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> restoredEntries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ManagedMember> deferredRestore = [];
    private readonly Queue<(ManagedMember Member, DateTime Due)> restoreRetries = new();
    private DateTime? restoreAt;
    private DateTime restoreDeadline;
    private DateTime nextRestoreCheck;

    private static bool IsSettingsWindow(ManagedMember member)
        => RestoreMatch.WindowKey(member.NativeName).SequenceEqual(RestoreMatch.WindowKey(SettingsWindowName));

    // 只在随游戏启动时读取一次常用列表。工具箱自身直接设置初始开关，避免调用 Show 展开组合。
    private static bool PrepareStartup(Configuration config, PluginLoadReason reason)
    {
        var openSettings = true;
        foreach (var group in config.Groups)
        foreach (var member in group.Members)
        {
            member.FavoritePending = reason == PluginLoadReason.Boot && group.Open && member.Favorite && !member.RestoreOnStartup;
            if (IsSettingsWindow(member)) openSettings = group.Open && member.NeedsRestore;
        }
        return openSettings;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (disposed || framework.IsFrameworkUnloading) return;
        var loggingOut = condition[ConditionFlag.LoggingOut];
        if (manager != null)
        {
            manager.LoggingOut = loggingOut;
            manager.DutyName = dutyGuide.Read(loggingOut || condition[ConditionFlag.BetweenAreas] ||
                condition[ConditionFlag.BetweenAreas51]);
        }
        UpdateLauncher(loggingOut);
        if (!loggingOut) UpdateWindowRestore(DateTime.UtcNow);
    }

    private void UpdateWindowRestore(DateTime now)
    {
        if (restoreAt == null && deferredRestore.Count == 0 && restoreRetries.Count == 0) return;
        if (manager is { Hidden: true })
        {
            // 恢复全局显示后先留出绘制时间，避免对已打开的窗口再次执行切换命令。
            nextRestoreCheck = now.AddMilliseconds(500);
            return;
        }
        if (now < nextRestoreCheck) return;
        nextRestoreCheck = now.AddMilliseconds(500);

        if (restoreAt is { } startAt)
        {
            if (now < startAt.AddSeconds(MemberRestoreMinWaitSeconds)) return;
            restoreDeadline = startAt.AddSeconds(MemberRestoreMaxWaitSeconds);
            if (now < restoreDeadline && !ReadyForInitialRestore(now)) return;

            restoreAt = null;
            unloadedPluginsSince.Clear();
            RestoreLastVisibleWindows(now);
            return;
        }

        RestoreDeferredWindows(now);
        RetryMissingWindows(now);
    }

    // 持续未加载的插件只等待一小段时间，随后让就绪窗口先恢复。
    private bool ReadyForInitialRestore(DateTime now)
    {
        var ready = true;
        foreach (var group in config.Groups)
        {
            if (!group.Open) continue;
            foreach (var member in group.Members)
            {
                if (!member.NeedsRestore || IsSettingsWindow(member)) continue;
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out _)) continue;
                var plugin = FindPluginFor(member);
                if (plugin == null) continue;
                if (plugin.IsLoaded)
                {
                    unloadedPluginsSince.Remove(plugin.InternalName);
                    continue;
                }
                if (!unloadedPluginsSince.TryGetValue(plugin.InternalName, out var firstSeen))
                    unloadedPluginsSince[plugin.InternalName] = firstSeen = now;
                if (now - firstSeen < UnloadedPluginGrace) ready = false;
            }
        }
        return ready;
    }

    private void RestoreLastVisibleWindows(DateTime now)
    {
        var opened = new List<ManagedMember>();
        var skipped = 0;
        void Skip(ManagedMember member)
        {
            member.FavoritePending = false;
            skipped++;
        }
        var dirty = false;
        foreach (var group in config.Groups)
        {
            if (!group.Open) continue;
            foreach (var member in group.Members)
            {
                if (!member.NeedsRestore || IsSettingsWindow(member)) continue;
                var label = DiagnosticIds.LabelFor(member);
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out var command))
                {
                    if (restoredEntries.Add(command) && TryOpenDalamudWindow(label, command, retry: false)) opened.Add(member);
                    else Skip(member);
                    continue;
                }

                var plugin = FindPluginFor(member);
                if (plugin == null && string.IsNullOrEmpty(member.OwnerInternalName))
                {
                    Skip(member);
                    log.Information("[多屏窗口管理] 跳过「{Window}」：认不出所属插件。可在设置页「窗口与组合」里手动指定归属。", label);
                    continue;
                }
                if (plugin == null || !plugin.IsLoaded)
                {
                    var owner = plugin?.InternalName ?? "未注册";
                    if (now < restoreDeadline)
                    {
                        deferredRestore.Add(member);
                        log.Information("[多屏窗口管理] 延后恢复「{Window}」，等待插件 {Name} 加载。", label, owner);
                    }
                    else
                    {
                        Skip(member);
                        log.Information("[多屏窗口管理] 跳过「{Window}」：等候插件 {Name} 加载已超时。", label, owner);
                    }
                    continue;
                }
                if (TryRestorePluginWindow(member, plugin, deferred: false, ref dirty)) opened.Add(member);
                else Skip(member);
            }
        }
        if (dirty) Save();
        foreach (var member in opened)
            restoreRetries.Enqueue((member, now + RenderRetryDelay));
        if (opened.Count + deferredRestore.Count + skipped > 0)
            log.Information("[多屏窗口管理] 启动恢复窗口：请求打开 {Opened} 个，延后 {Deferred} 个，跳过 {Skipped} 个。",
                opened.Count, deferredRestore.Count, skipped);

        // 即使暂时没有窗口可打开，也要让组合结束初始等待。
        manager?.BeginStartupLayout(opened);
    }

    private void RestoreDeferredWindows(DateTime now)
    {
        if (deferredRestore.Count == 0) return;
        if (now >= restoreDeadline)
        {
            log.Information("[多屏窗口管理] 延后恢复已超时，放弃等待 {Count} 个窗口。", deferredRestore.Count);
            foreach (var member in deferredRestore) member.FavoritePending = false;
            deferredRestore.Clear();
            return;
        }

        var dirty = false;
        foreach (var member in deferredRestore.ToArray())
        {
            if (!CanStillRestore(member))
            {
                deferredRestore.Remove(member);
                continue;
            }
            var plugin = FindPluginFor(member);
            if (plugin == null || !plugin.IsLoaded) continue;
            deferredRestore.Remove(member);
            if (TryRestorePluginWindow(member, plugin, deferred: true, ref dirty))
                restoreRetries.Enqueue((member, now + RenderRetryDelay));
            else member.FavoritePending = false;
        }
        if (dirty) Save();
    }

    private bool CanStillRestore(ManagedMember member)
        => member.NeedsRestore
            && config.Groups.Any(group => group.Open && group.Members.Contains(member));

    private bool TryRestorePluginWindow(ManagedMember member, IExposedPlugin plugin, bool deferred, ref bool dirty)
    {
        // 只记录已加载插件的匹配结果。
        if (!string.Equals(member.OwnerInternalName, plugin.InternalName, StringComparison.OrdinalIgnoreCase))
        {
            member.OwnerInternalName = plugin.InternalName;
            dirty = true;
        }
        var label = DiagnosticIds.LabelFor(member);
        var openConfig = ShouldOpenConfig(member, plugin);
        if (!restoredEntries.Add(plugin.InternalName + (openConfig ? "|config" : "|main")) ||
            HasRenderedEntry(plugin, openConfig))
        {
            log.Information("[多屏窗口管理] 跳过「{Window}」：{Name} 的同类界面已显示或已请求打开。", label, plugin.InternalName);
            return false;
        }
        if (!openConfig && !plugin.HasMainUi)
        {
            log.Information("[多屏窗口管理] 跳过「{Window}」：插件 {Name} 没有可打开的界面入口。", label, plugin.InternalName);
            return false;
        }
        if (!TryOpenPluginWindow(label, plugin, openConfig)) return false;

        var destination = openConfig ? $"{plugin.InternalName} 的设置界面" : plugin.InternalName;
        if (deferred) log.Information("[多屏窗口管理] 插件已加载，补开「{Window}」→ {Name}", label, destination);
        else log.Information("[多屏窗口管理] 恢复「{Window}」→ {Name}", label, destination);
        return true;
    }

    // 每个已请求打开的窗口各等 5 秒，未显示时只补发一次。
    private void RetryMissingWindows(DateTime now)
    {
        while (restoreRetries.TryPeek(out var pending) && pending.Due <= now)
        {
            restoreRetries.Dequeue();
            var member = pending.Member;
            if (!CanStillRestore(member)) continue;
            // 此后不再发请求。恢复失败后用户自己打开窗口时应正常切换标签。
            member.FavoritePending = false;
            var label = DiagnosticIds.LabelFor(member);
            if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out var command))
            {
                TryOpenDalamudWindow(label, command, retry: true);
                continue;
            }
            var plugin = FindPluginFor(member);
            if (plugin == null || !plugin.IsLoaded) continue;
            var openConfig = ShouldOpenConfig(member, plugin);
            if ((openConfig || plugin.HasMainUi) && !HasRenderedEntry(plugin, openConfig) && TryOpenPluginWindow(label, plugin, openConfig))
                log.Information("[多屏窗口管理] 补发窗口「{Window}」", label);
        }
    }

    private static bool ShouldOpenConfig(ManagedMember member, IExposedPlugin plugin)
        => plugin.HasConfigUi && (RestoreMatch.WantsConfigUi(member.NativeName) || !plugin.HasMainUi);

    // 同一入口可能是开关。该入口的另一个成员已自行出现时，再调用可能反而把它关掉。
    private bool HasRenderedEntry(IExposedPlugin plugin, bool openConfig)
        => config.Groups.Any(group => group.Open && group.Members.Exists(other =>
            other.HasRendered && string.Equals(other.OwnerInternalName, plugin.InternalName, StringComparison.OrdinalIgnoreCase)
            && ShouldOpenConfig(other, plugin) == openConfig));

    private bool TryOpenPluginWindow(string label, IExposedPlugin plugin, bool openConfig)
    {
        try
        {
            if (openConfig) plugin.OpenConfigUi();
            else plugin.OpenMainUi();
            return true;
        }
        catch (Exception ex)
        {
            log.Warning("恢复窗口失败：{Window}，错误类型 {ErrorType}", label, ex.GetBaseException().GetType().Name);
            return false;
        }
    }

    private bool TryOpenDalamudWindow(string label, string command, bool retry)
    {
        try
        {
            if (!commands.ProcessCommand(command))
            {
                log.Warning("[多屏窗口管理] 卫月命令未执行，跳过「{Window}」：{Command}", label, command);
                return false;
            }
            if (retry) log.Information("[多屏窗口管理] 补发卫月窗口「{Window}」：{Command}", label, command);
            else log.Information("[多屏窗口管理] 恢复卫月窗口「{Window}」：执行 {Command}", label, command);
            return true;
        }
        catch (Exception ex)
        {
            log.Warning("恢复卫月窗口失败：{Window}，错误类型 {ErrorType}", label, ex.GetBaseException().GetType().Name);
            return false;
        }
    }

    private IExposedPlugin? FindPluginFor(ManagedMember member)
    {
        // 已记录的归属可以跨汉化或改名使用。
        if (!string.IsNullOrEmpty(member.OwnerInternalName))
        {
            foreach (var plugin in pi.InstalledPlugins)
                if (plugin != null && string.Equals(plugin.InternalName, member.OwnerInternalName, StringComparison.OrdinalIgnoreCase))
                    return plugin;
            return null;
        }

        var names = new List<RestoreMatch.PluginName>();
        foreach (var plugin in pi.InstalledPlugins)
            if (plugin != null) names.Add(new RestoreMatch.PluginName(plugin.InternalName, plugin.Name));
        var matched = RestoreMatch.Match(member.NativeName, names);
        if (matched == null) return null;
        foreach (var plugin in pi.InstalledPlugins)
            if (plugin != null && string.Equals(plugin.InternalName, matched, StringComparison.OrdinalIgnoreCase))
                return plugin;
        return null;
    }
}
