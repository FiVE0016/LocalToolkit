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

    private void OnFrameworkUpdate(IFramework framework) => UpdateWindowRestore(DateTime.UtcNow);

    private void UpdateWindowRestore(DateTime now)
    {
        if (restoreAt == null && deferredRestore.Count == 0 && restoreRetries.Count == 0) return;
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
                if (!member.RestoreOnStartup || member.HasRendered) continue;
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
        var dirty = false;
        foreach (var group in config.Groups)
        {
            if (!group.Open) continue;
            foreach (var member in group.Members)
            {
                if (!member.RestoreOnStartup || member.HasRendered) continue;
                var title = MemberTitle(member);
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out var command))
                {
                    if (restoredEntries.Add(command) && TryOpenDalamudWindow(title, command, retry: false)) opened.Add(member);
                    else skipped++;
                    continue;
                }

                var plugin = FindPluginFor(member);
                if (plugin == null)
                {
                    skipped++;
                    log.Information("[多屏窗口管理] 跳过「{Window}」：认不出所属插件。可在设置页「窗口与组合」里手动指定归属。", title);
                    continue;
                }
                if (!plugin.IsLoaded)
                {
                    if (now < restoreDeadline)
                    {
                        deferredRestore.Add(member);
                        log.Information("[多屏窗口管理] 延后恢复「{Window}」，等待插件 {Name} 加载。", title, plugin.InternalName);
                    }
                    else
                    {
                        skipped++;
                        log.Information("[多屏窗口管理] 跳过「{Window}」：等候插件 {Name} 加载已超时。", title, plugin.InternalName);
                    }
                    continue;
                }
                if (TryRestorePluginWindow(member, plugin, deferred: false, ref dirty)) opened.Add(member);
                else skipped++;
            }
        }
        if (dirty) Save();
        foreach (var member in opened)
            restoreRetries.Enqueue((member, now + RenderRetryDelay));
        if (opened.Count + deferredRestore.Count + skipped > 0)
            log.Information("[多屏窗口管理] 恢复上次窗口：打开 {Opened} 个，延后 {Deferred} 个，跳过 {Skipped} 个。",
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
        }
        if (dirty) Save();
    }

    private bool CanStillRestore(ManagedMember member)
        => member.RestoreOnStartup && !member.HasRendered
            && config.Groups.Any(group => group.Open && group.Members.Contains(member));

    private bool TryRestorePluginWindow(ManagedMember member, IExposedPlugin plugin, bool deferred, ref bool dirty)
    {
        // 只记录已加载插件的匹配结果。
        if (!string.Equals(member.OwnerInternalName, plugin.InternalName, StringComparison.OrdinalIgnoreCase))
        {
            member.OwnerInternalName = plugin.InternalName;
            dirty = true;
        }
        var title = MemberTitle(member);
        var openConfig = ShouldOpenConfig(member, plugin);
        if (!restoredEntries.Add(plugin.InternalName + (openConfig ? "|config" : "|main")))
        {
            log.Information("[多屏窗口管理] 跳过「{Window}」：{Name} 的同类界面已经请求打开。", title, plugin.InternalName);
            return false;
        }
        if (!openConfig && !plugin.HasMainUi)
        {
            log.Information("[多屏窗口管理] 跳过「{Window}」：插件 {Name} 没有可打开的界面入口。", title, plugin.InternalName);
            return false;
        }
        if (!TryOpenPluginWindow(title, plugin, openConfig)) return false;

        var destination = openConfig ? $"{plugin.Name} 的设置界面" : plugin.Name;
        if (deferred) log.Information("[多屏窗口管理] 插件已加载，补开「{Window}」→ {Name}", title, destination);
        else log.Information("[多屏窗口管理] 恢复「{Window}」→ {Name}", title, destination);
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
            var title = MemberTitle(member);
            if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out var command))
            {
                TryOpenDalamudWindow(title, command, retry: true);
                continue;
            }
            var plugin = FindPluginFor(member);
            if (plugin == null || !plugin.IsLoaded) continue;
            var openConfig = ShouldOpenConfig(member, plugin);
            if ((openConfig || plugin.HasMainUi) && TryOpenPluginWindow(title, plugin, openConfig))
                log.Information("[多屏窗口管理] 补发窗口「{Window}」", title);
        }
    }

    private static bool ShouldOpenConfig(ManagedMember member, IExposedPlugin plugin)
        => plugin.HasConfigUi && (RestoreMatch.WantsConfigUi(member.NativeName) || !plugin.HasMainUi);

    private bool TryOpenPluginWindow(string title, IExposedPlugin plugin, bool openConfig)
    {
        try
        {
            if (openConfig) plugin.OpenConfigUi();
            else plugin.OpenMainUi();
            return true;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "恢复窗口失败：{Window}", title);
            return false;
        }
    }

    private bool TryOpenDalamudWindow(string title, string command, bool retry)
    {
        try
        {
            if (!commands.ProcessCommand(command))
            {
                log.Warning("[多屏窗口管理] 卫月命令未执行，跳过「{Window}」：{Command}", title, command);
                return false;
            }
            if (retry) log.Information("[多屏窗口管理] 补发卫月窗口「{Window}」：{Command}", title, command);
            else log.Information("[多屏窗口管理] 恢复卫月窗口「{Window}」：执行 {Command}", title, command);
            return true;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "恢复卫月窗口失败：{Window}", title);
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
