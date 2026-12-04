using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit.WinMan;

internal sealed class WindowManagerModule
{
    internal const string SettingsWindowName = "多屏窗口管理###LocalToolkit.WinMan.Settings";
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IPluginLog log;
    private readonly IFramework framework;
    private readonly WindowConfigurationStore configStore;
    private readonly Configuration config;
    private readonly DockManager? manager;
    private readonly InstallerIconRepair installerIcons;
    private readonly Action<InstallerIconRepair>? drawMaintenance;
    private bool open = true;
    private bool focusRequested;
    private string filter = string.Empty;
    private string? error;
    private string? commandNotice;
    private bool disposed;
    private DateTime? restoreAt;
    private DateTime nextRestoreCheck;
    private const int MemberRestoreMinWaitSeconds = 3;
    private const int MemberRestoreMaxWaitSeconds = 60;
    /// <summary>插件从「已安装但未加载」状态持续这么久，就当作它不会加载（被禁用或加载失败），不再等它。</summary>
    private static readonly TimeSpan UnloadedPluginGrace = TimeSpan.FromSeconds(5);
    private readonly Dictionary<string, DateTime> unloadedPluginsSince = new();
    private DateTime? postRestoreCheckAt;
    private readonly List<ManagedMember> restoreOpened = new();
    private readonly ListDragController orderDrag = new();
    private string? orderDragGroupId;

    public WindowManagerModule(IDalamudPluginInterface pluginInterface, ICommandManager commandManager,
        IPluginLog pluginLog, IFramework pluginFramework, IClientState pluginClientState, IGameInteropProvider interop,
        Action<InstallerIconRepair>? drawMaintenance = null)
    {
        pi = pluginInterface;
        commands = commandManager;
        log = pluginLog;
        framework = pluginFramework;
        this.drawMaintenance = drawMaintenance;
        configStore = new WindowConfigurationStore(Path.Combine(pi.GetPluginConfigDirectory(), "window-manager.json"), log);
        config = configStore.Load();
        var migrated = WindowConfigurationStore.Normalize(config, out var duplicates);
        if (duplicates > 0) log.Information("多屏窗口管理已合并 {Count} 条重复窗口记录。", duplicates);
        if (migrated || configStore.WasRecovered) Save();
        open = !config.Groups.Any(group => group.Members.Exists(member =>
            !member.RestoreOnStartup && RestoreMatch.WindowKey(member.NativeName).SequenceEqual(RestoreMatch.WindowKey(SettingsWindowName))));
        installerIcons = new InstallerIconRepair(pi, log);
        try { manager = new DockManager(pi, config, Save, log, interop); }
        catch (Exception ex) { error = ex.Message; log.Error(ex, "多屏窗口管理未启用。"); }
        // 启动闸门：只有「插件加载时游戏还没登录」（正常启动游戏）才启用「等齐再一起显示」。
        // 游戏中用插件管理器重新启用插件时不启用，保持原来的即时显示，避免无故空白几秒。
        manager?.SetStartupHold(pluginClientState is null || !pluginClientState.IsLoggedIn);
        commands.AddHandler("/windowfix", new CommandInfo(OnCommand) { HelpMessage = "打开多屏窗口管理。toggleall 切换全部卫月窗口显示；hideall 隐藏；showall 显示；restore 恢复组合尺寸；reset 解除全部组合；icons 重新读取安装器本地图标。" });
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenMainUi += Show;
        pi.UiBuilder.OpenConfigUi += Show;
        pi.UiBuilder.HideUi += HideGroups;
        pi.UiBuilder.ShowUi += ShowGroups;
        restoreAt = DateTime.UtcNow;
        framework.Update += OnFrameworkUpdate;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        // 恢复完成 5 秒后检查一次：有哪些成员窗口其实没出来，补发一次打开请求。
        if (postRestoreCheckAt is { } checkAt && DateTime.UtcNow >= checkAt)
        {
            postRestoreCheckAt = null;
            RetryMissingWindows();
        }

        if (restoreAt is not { } startAt) return;
        if (DateTime.UtcNow < nextRestoreCheck) return;
        nextRestoreCheck = DateTime.UtcNow.AddMilliseconds(500);

        // 恢复条件：成员插件都加载完成即可，不等登录——游戏启动界面上就要能用。
        // 下限 3 秒给游戏基本初始化，上限 60 秒防止某个插件一直加载不起来时永远不恢复。
        var minElapsed = DateTime.UtcNow >= startAt.AddSeconds(MemberRestoreMinWaitSeconds);
        var ready = minElapsed && MemberPluginsLoaded();
        var deadline = DateTime.UtcNow >= startAt.AddSeconds(MemberRestoreMaxWaitSeconds);
        if (!ready && !deadline) return;

        restoreAt = null;
        if (ready) log.Information("[多屏窗口管理] 成员插件已加载完成，开始恢复上次的窗口。");
        else log.Warning("[多屏窗口管理] 等待成员插件加载超过 {Seconds} 秒，先按当前状态恢复。", MemberRestoreMaxWaitSeconds);
        RestoreLastVisibleWindows();
    }

    /// <summary>
    /// 成员窗口用到的插件是否都已加载完成。卫月内置窗口和认不出归属的成员不参与等待。
    /// Dalamud 没有向插件暴露「插件是否启用」的状态（IExposedPlugin 只有 IsLoaded / IsBanned 等），
    /// 所以这里用「持续未加载的时间」近似：一个插件连续 5 秒都没加载起来，
    /// 就当作它被禁用或加载失败，不再等它，避免被它拖到上限。
    /// </summary>
    private bool MemberPluginsLoaded()
    {
        var now = DateTime.UtcNow;
        var ready = true;
        foreach (var group in config.Groups)
        {
            if (!group.Open) continue;
            foreach (var member in group.Members)
            {
                if (!member.RestoreOnStartup) continue;
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out _)) continue;
                var plugin = FindPluginFor(member);
                if (plugin == null) continue;
                if (plugin.IsLoaded)
                {
                    unloadedPluginsSince.Remove(plugin.InternalName);
                    continue;
                }
                if (!unloadedPluginsSince.TryGetValue(plugin.InternalName, out var firstSeen))
                {
                    unloadedPluginsSince[plugin.InternalName] = firstSeen = now;
                }
                if (now - firstSeen < UnloadedPluginGrace) ready = false;
            }
        }
        return ready;
    }

    /// <summary>
    /// 恢复上次仍打开的窗口。未选中的选项卡仍可被记为打开。
    /// </summary>
    private void RestoreLastVisibleWindows()
    {
        if (config.Groups.Count == 0)
        {
            // 没有组合也要通知：启动闸门靠这个知道「恢复动作已经做过」，否则会一直等到兜底超时。
            manager?.BeginStartupLayout([]);
            return;
        }
        restoreOpened.Clear();
        var opened = 0;
        var skipped = 0;
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirty = false;
        foreach (var group in config.Groups)
        {
            if (!group.Open) continue;
            foreach (var member in group.Members)
            {
                if (!member.RestoreOnStartup || member.HasRendered) continue;
                var title = MemberTitle(member);
                // 卫月自带的「设置」「插件安装器」不属于任何插件，只能用它自己的命令打开。
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out var command))
                {
                    if (!done.Add(command)) { skipped++; continue; }
                    try
                    {
                        if (commands.ProcessCommand(command))
                        {
                            opened++;
                            restoreOpened.Add(member);
                            log.Information("[多屏窗口管理] 恢复卫月窗口「{Window}」：执行 {Command}", title, command);
                        }
                        else
                        {
                            skipped++;
                            log.Warning("[多屏窗口管理] 卫月命令未执行，跳过「{Window}」：{Command}", title, command);
                        }
                    }
                    catch (Exception ex) { skipped++; log.Warning(ex, "恢复卫月窗口失败: {Window}", title); }
                    continue;
                }
                var plugin = FindPluginFor(member);
                if (plugin == null)
                {
                    skipped++;
                    log.Information("[多屏窗口管理] 跳过「{Window}」：认不出所属插件。窗口标题可能已过时，可在设置页「窗口与组合」里手动指定归属。", title);
                    continue;
                }
                // 认错了代价很大，所以只在插件确实加载时才把归属记下来；没加载的只跳过、不改配置。
                if (!plugin.IsLoaded)
                {
                    skipped++;
                    log.Information("[多屏窗口管理] 跳过「{Window}」：插件 {Name} 已安装但没有加载。", title, plugin.InternalName);
                    continue;
                }
                if (!string.Equals(member.OwnerInternalName, plugin.InternalName, StringComparison.OrdinalIgnoreCase))
                {
                    member.OwnerInternalName = plugin.InternalName;
                    dirty = true;
                }
                var openConfig = plugin.HasConfigUi && (RestoreMatch.WantsConfigUi(member.NativeName) || !plugin.HasMainUi);
                if (!done.Add(plugin.InternalName + (openConfig ? "|config" : "|main")))
                {
                    skipped++;
                    log.Information("[多屏窗口管理] 跳过「{Window}」：{Name} 的同类界面已经打开过一次。", title, plugin.InternalName);
                    continue;
                }
                try
                {
                    if (openConfig)
                    {
                        plugin.OpenConfigUi(); opened++;
                        restoreOpened.Add(member);
                        log.Information("[多屏窗口管理] 恢复「{Window}」→ {Name} 的设置界面", title, plugin.Name);
                    }
                    else if (plugin.HasMainUi)
                    {
                        plugin.OpenMainUi(); opened++;
                        restoreOpened.Add(member);
                        log.Information("[多屏窗口管理] 恢复「{Window}」→ {Name}", title, plugin.Name);
                    }
                    else
                    {
                        skipped++;
                        log.Information("[多屏窗口管理] 跳过「{Window}」：插件 {Name} 没有可打开的界面入口。", title, plugin.InternalName);
                    }
                }
                catch (Exception ex) { skipped++; log.Warning(ex, "恢复窗口失败: {Window}", title); }
            }
        }
        if (dirty) Save();
        log.Information($"[多屏窗口管理] 恢复上次窗口：打开 {opened} 个，跳过 {skipped} 个");
        // 5 秒后检查这些窗口是不是真的出现了，没出现的补发一次。
        // 不管这次打开了几个都要通知组合：启动闸门靠它知道「恢复动作已经做完了」，
        // 一个都没打开时如果不通知，就会一直等到 20 秒兜底才显示界面。
        if (restoreOpened.Count > 0) postRestoreCheckAt = DateTime.UtcNow.AddSeconds(5);
        manager?.BeginStartupLayout(restoreOpened);
    }

    /// <summary>
    /// 恢复完成 5 秒后检查：刚才成功打开过的成员，窗口是不是真的出现了。
    /// 没出现的补发一次打开请求（只补一次，避免循环），每条补发都写日志。
    /// </summary>
    private void RetryMissingWindows()
    {
        if (restoreOpened.Count == 0) return;
        var missing = 0;
        var retried = 0;
        foreach (var member in restoreOpened)
        {
            if (!member.RestoreOnStartup || member.HasRendered) continue;
            missing++;
            var title = MemberTitle(member);
            try
            {
                if (RestoreMatch.TryGetDalamudCommand(member.NativeName, out var command))
                {
                    if (commands.ProcessCommand(command))
                    {
                        retried++;
                        log.Information("[多屏窗口管理] 补发卫月窗口「{Window}」：{Command}", title, command);
                    }
                    continue;
                }
                var plugin = FindPluginFor(member);
                if (plugin == null || !plugin.IsLoaded) continue;
                var wantsConfig = RestoreMatch.WantsConfigUi(member.NativeName);
                if (wantsConfig && plugin.HasConfigUi) plugin.OpenConfigUi();
                else if (plugin.HasMainUi) plugin.OpenMainUi();
                else if (plugin.HasConfigUi) plugin.OpenConfigUi();
                else continue;
                retried++;
                log.Information("[多屏窗口管理] 补发窗口「{Window}」", title);
            }
            catch (Exception ex) { log.Warning(ex, "补发窗口失败: {Window}", title); }
        }
        log.Information("[多屏窗口管理] 恢复后检查：{Missing} 个成员窗口未出现，补发 {Retried} 个。", missing, retried);
    }

    private IExposedPlugin? FindPluginFor(ManagedMember member)
    {
        // 1) 记住的归属最可靠：汉化后窗口标题是中文，靠标题猜会全部失配。
        if (!string.IsNullOrEmpty(member.OwnerInternalName))
        {
            foreach (var plugin in pi.InstalledPlugins)
                if (plugin != null && string.Equals(plugin.InternalName, member.OwnerInternalName, StringComparison.OrdinalIgnoreCase))
                    return plugin;
            return null;
        }

        // 2) 没记过归属的旧数据，交给 RestoreMatch 按窗口名猜（纯函数，可用 restore-tests 离线核对）。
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

    private void Save() => configStore.Save(config);
    private void Show()
    {
        // Reuse Dalamud's own display gate and ShowUi notification, including unowned plugin windows.
        commands.ProcessCommand("/xlui show");
        open = true;
        focusRequested = true;
        manager?.RevealWindow(SettingsWindowName);
    }
    private void HideGroups() => manager?.SetHidden(true);
    private void ShowGroups() => manager?.SetHidden(false);
    private void OnCommand(string command, string arguments)
    {
        var argument = arguments.Trim().ToLowerInvariant();
        if (TryGetVisibilityCommand(argument, out var visibilityCommand))
        {
            if (!commands.ProcessCommand(visibilityCommand))
            {
                commandNotice = "卫月全局显示命令不可用，请检查当前卫月版本。";
                log.Warning("全局窗口命令未执行：{Command}", visibilityCommand);
            }
            return;
        }
        if (argument == "diagnose") manager?.StartResizeTrace();
        else if (argument == "reset") manager?.RestoreAll();
        else if (argument == "icons") installerIcons.Request();
        else if (argument == "restore")
            foreach (var group in config.Groups) manager?.SetWindowMode(group, GroupWindowMode.Normal);
        Show();
    }

    internal static bool TryGetVisibilityCommand(string argument, out string command)
    {
        command = argument.Trim().ToLowerInvariant() switch
        {
            "toggleall" => "/xlui",
            "hideall" => "/xlui hide",
            "showall" => "/xlui show",
            _ => string.Empty,
        };
        return command.Length != 0;
    }

    internal static bool BeginSettingsWindow(ref bool isOpen, bool focus)
    {
        ImGui.SetNextWindowSize(new Vector2(720, 650), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(500, 360), new Vector2(float.MaxValue));
        if (focus) ImGui.SetNextWindowFocus();
        return ImGui.Begin(SettingsWindowName, ref isOpen);
    }

    private void Draw()
    {
        if (disposed) return;
        try { manager?.Initialize(); }
        catch (Exception ex) { error = ex.Message; log.Error(ex, "窗口管理初始化失败。"); manager?.Dispose(); }
        if (!open) return;
        var focus = focusRequested;
        focusRequested = false;
        // 启动整理期间本窗口也画到屏幕外：它是组合的成员，不能单独先冒出来。
        if (manager is { StartupHoldActive: true })
            ImGui.SetNextWindowPos(new Vector2(-32000, -32000), ImGuiCond.Always);
        if (!BeginSettingsWindow(ref open, focus)) { ImGui.End(); return; }
        try
        {
            var windowError = error ?? manager?.Error;
            var windowManagerReady = windowError == null && manager?.Ready == true;
            if (windowError != null)
            {
                ImGui.TextWrapped(windowError);
                ImGui.TextWrapped("管理功能未运行。请保留此信息，并停用插件后反馈。");
            }
            else if (!windowManagerReady)
            {
                ImGui.TextUnformatted("等待窗口引擎准备……");
            }
            if (windowManagerReady)
            {
                if (commandNotice != null) ImGui.TextWrapped(commandNotice);
                ImGui.TextWrapped("输入 /windowfix 可重新打开管理窗口，并切回它所在的选项卡。");
                if (ImGui.Button("隐藏全部卫月窗口")) commands.ProcessCommand("/xlui hide");
                ToolboxHelp.Inline(WindowHelpTopics.ToggleAll);
                if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.DockingEnable) == 0)
                    ImGui.TextWrapped("请在卫月设置中开启窗口停靠；组合功能需要此选项。");
                if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0)
                    ImGui.TextWrapped("跨屏窗口当前未生效。请确认卫月已允许窗口移出游戏，且游戏使用窗口化或无边框模式。");
            }
            if (ImGui.BeginTabBar("WindowFixTabs"))
            {
                if (ImGui.BeginTabItem("窗口与组合"))
                {
                    if (windowManagerReady) { DrawGroups(); DrawCandidates(); }
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("行为设置"))
                {
                    if (windowManagerReady) DrawBehaviorColumn();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("选项卡顺序"))
                {
                    if (windowManagerReady) DrawOrderColumn();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("高级与维护"))
                {
                    DrawAdvancedColumn(windowManagerReady);
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("使用说明"))
                {
                    ToolboxHelp.DrawManual();
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
        }
        finally { ImGui.End(); }
    }

    private void DrawGroups()
    {
        ImGui.TextUnformatted($"已管理的组合：{config.Groups.Count}");
        ToolboxHelp.Inline(WindowHelpTopics.Grouping);
        if (config.Groups.Count == 0) ImGui.TextDisabled("尚未托管窗口。下方列表只显示适合管理的普通插件窗口。");
        foreach (var group in config.Groups.ToArray())
        {
            ImGui.PushID(group.Id);
            try
            {
                ImGui.Separator();
                var title = group.Title;
                ImGui.SetNextItemWidth(220);
                if (ImGui.InputText("组合名称", ref title, 80)) { group.Title = title; Save(); }
                ImGui.TextUnformatted($"{group.Members.Count} 个窗口 · {(group.Collapsed ? "已折叠" : "已展开")}");
                if (ImGui.SmallButton(group.Collapsed ? "展开" : "折叠")) group.PendingCollapse = !group.Collapsed;
                ImGui.SameLine();
                if (ImGui.SmallButton("收回可见屏幕")) group.PendingRecover = true;
                ImGui.SameLine();
                if (ImGui.SmallButton("还原并移除组合")) manager!.Release(group);
                if (ImGui.SmallButton("最小化")) manager!.Minimize(group);
                ImGui.SameLine();
                if (ImGui.SmallButton("最大化")) manager!.SetWindowMode(group, GroupWindowMode.Maximized);
                ImGui.SameLine();
                if (ImGui.SmallButton("无边框全屏")) manager!.SetWindowMode(group, GroupWindowMode.Fullscreen);
                ImGui.SameLine();
                if (ImGui.SmallButton("还原尺寸")) manager!.SetWindowMode(group, GroupWindowMode.Normal);
                ToolboxHelp.Inline(WindowHelpTopics.GroupControls);
                if (ImGui.TreeNode("组合中的窗口"))
                {
                    ManagedMember? pendingRemove = null;
                    for (var i = 0; i < group.Members.Count; i++)
                    {
                        var member = group.Members[i];
                        ImGui.PushID(i);
                        try
                        {
                            ImGui.TextUnformatted($"{i + 1}. {member.NativeName.Split("##", 2, StringSplitOptions.None)[0]}");
                            ImGui.SameLine();
                            if (ImGui.SmallButton("移出组合")) pendingRemove = member;
                        ImGui.SameLine();
                        var preview = string.IsNullOrEmpty(member.OwnerInternalName)
                                ? "归属：自动识别"
                                : $"归属：{OwnerLabel(member.OwnerInternalName)}";
                            if (ImGui.BeginCombo("##owner", preview))
                            {
                                if (ImGui.Selectable("自动识别", string.IsNullOrEmpty(member.OwnerInternalName)))
                                {
                                    member.OwnerInternalName = string.Empty;
                                    Save();
                                }
                                foreach (var plugin in pi.InstalledPlugins)
                                {
                                    if (plugin == null) continue;
                                    var selected = string.Equals(member.OwnerInternalName, plugin.InternalName, StringComparison.OrdinalIgnoreCase);
                                    if (ImGui.Selectable($"{plugin.Name}（{plugin.InternalName}）##{plugin.InternalName}", selected))
                                    {
                                        member.OwnerInternalName = plugin.InternalName;
                                        Save();
                                    }
                                }
                                ImGui.EndCombo();
                            }
                        }
                        finally { ImGui.PopID(); }
                    }
                    if (pendingRemove != null) manager!.RemoveMember(group, pendingRemove);
                    ImGui.TextWrapped("重启后靠这里认领窗口：显示「自动识别」的条目在启动时按标题猜，猜不到会跳过并把原因写进日志。猜错的可以在这里手动指定插件。");
                    ImGui.TreePop();
                }
            }
            finally { ImGui.PopID(); }
        }
        if (config.Groups.Count > 0)
        {
            ImGui.Separator();
            if (ImGui.Button("还原全部组合")) manager!.RestoreAll();
            ToolboxHelp.Inline(WindowHelpTopics.GroupControls);
            ImGui.TextWrapped("关闭组合右上角的 × 也会把其中窗口放回原处。直接拖出某个选项卡后，不会被自动抓回。");
        }
    }

    private void DrawCandidates()
    {
        ImGui.Separator();
        ImGui.InputText("筛选窗口", ref filter, 120);
        var candidates = manager!.Candidates().Where(x => x.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
        ImGui.TextUnformatted($"可托管窗口：{candidates.Count}");
        ToolboxHelp.Inline(WindowHelpTopics.CandidateControls);
        ImGui.BeginChild("AvailableWindows", new Vector2(0, 0), true);
        try
        {
            foreach (var candidate in candidates)
            {
                ImGui.PushID((int)candidate.Id);
                ImGui.TextUnformatted(candidate.Title);
                if (candidate.Tabs > 1) { ImGui.SameLine(); ImGui.TextDisabled($"同组 {candidate.Tabs} 个选项卡"); }
                if (ImGui.SmallButton("托管此窗口／选项卡组")) manager.Import(candidate.Id);
                if (config.Groups.Count > 0)
                {
                    ImGui.SameLine();
                    if (ImGui.BeginCombo("加入已有组合", "选择组合……"))
                    {
                        foreach (var group in config.Groups)
                            if (ImGui.Selectable($"{group.Title}##{group.Id}")) manager.Import(candidate.Id, group);
                        ImGui.EndCombo();
                    }
                }
                ImGui.Separator(); ImGui.PopID();
            }
            if (candidates.Count == 0) ImGui.TextWrapped("请先打开目标插件的设置或功能窗口。置顶提示条、弹出菜单、钉住窗口、分割布局和专用窗口不会列入。");
        }
        finally { ImGui.EndChild(); }
    }

    private void DrawBehaviorColumn()
    {
        var changed = false;
        var shift = config.ShiftToDock;
        if (ImGui.Checkbox("按住 Shift 才触发停靠", ref shift)) { config.ShiftToDock = shift; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.ShiftDock);
        var separate = config.SeparateViewports;
        if (ImGui.Checkbox("副屏窗口独立，减少被游戏窗口自动吸收", ref separate)) { config.SeparateViewports = separate; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.SeparateViewports);
        var edges = config.ResizeFromEdges;
        if (ImGui.Checkbox("允许从窗口四边调整大小", ref edges)) { config.ResizeFromEdges = edges; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.ResizeEdges);
        var refresh = config.RefreshMonitors;
        if (ImGui.Checkbox("自动同步显示器排列与工作区", ref refresh)) { config.RefreshMonitors = refresh; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.MonitorSync);
        var absorb = config.AbsorbMemberResize;
        if (ImGui.Checkbox("拖动成员窗口右下角时同步调整组合大小", ref absorb)) { config.AbsorbMemberResize = absorb; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.ResizeGroup);
        var snap = config.SnapOnRelease;
        if (ImGui.Checkbox("组合拖动结束后贴近屏幕边缘", ref snap)) { config.SnapOnRelease = snap; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.SnapEdges);
        if (snap)
        {
            var distance = config.SnapDistance;
            if (ImGui.SliderFloat("贴边范围", ref distance, 0, 40, "%.0f 像素")) { config.SnapDistance = distance; changed = true; }
        }
        if (changed) Save();
    }

    private void DrawAdvancedColumn(bool windowManagerReady)
    {
        drawMaintenance?.Invoke(installerIcons);

        if (!windowManagerReady || manager is not { } dockManager || !ImGui.CollapsingHeader("窗口诊断")) return;
        var changed = false;
        var guard = config.GuardResizeFeedback;
        if (ImGui.Checkbox("防止拖动缩放时旧平台尺寸回写", ref guard)) { config.GuardResizeFeedback = guard; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.ResizeFeedback);
        var frameStats = config.LogFrameStats;
        if (ImGui.Checkbox("记录窗口管理帧统计", ref frameStats)) { config.LogFrameStats = frameStats; changed = true; }
        ToolboxHelp.Inline(WindowHelpTopics.FrameStats);
        if (changed) Save();

        ImGui.TextUnformatted($"检测到 {dockManager.MonitorCount} 个显示器，已应用 {dockManager.MonitorRefreshes} 次布局变化。");
        if (ImGui.Button("重新检查显示器布局")) dockManager.RefreshMonitors();
        ToolboxHelp.Inline(WindowHelpTopics.MonitorRefresh);
        ImGui.TextUnformatted($"本次已过滤 {dockManager.SuppressedResizeRequests} 次缩放反馈请求。");
        if (ImGui.Button("记录 15 秒缩放诊断")) dockManager.StartResizeTrace();
        ToolboxHelp.Inline(WindowHelpTopics.ResizeTrace);
        ImGui.TextWrapped(dockManager.ResizeTraceStatus);
    }

    private static string MemberTitle(ManagedMember member)
    {
        var title = member.NativeName.Split("###", 2, StringSplitOptions.None)[0].Trim();
        return title.Length > 0 ? title : member.NativeName;
    }

    /// <summary>把记录下来的插件 InternalName 显示成人能看懂的插件名。</summary>
    private string OwnerLabel(string internalName)
    {
        foreach (var plugin in pi.InstalledPlugins)
            if (plugin != null && string.Equals(plugin.InternalName, internalName, StringComparison.OrdinalIgnoreCase))
                return plugin.Name;
        return internalName + "（当前未安装）";
    }

    /// <summary>
    /// 选项卡排序设置：列表从上到下，对应组合里选项卡从左到右。
    /// 按住某一行上下拖动可以一次拖到任意位置：拖动中只画落点框，松手才移动。
    /// 上移/下移按钮保留，用于精细调整。
    /// </summary>
    private void DrawOrderColumn()
    {
        ImGui.TextUnformatted("选项卡顺序");
        ToolboxHelp.Inline(WindowHelpTopics.Ordering);
        ImGui.TextDisabled("从上到下 = 选项卡从左到右；按住条目上下拖动即可换位");
        if (config.Groups.Count == 0)
        {
            ImGui.TextWrapped("还没有托管的窗口组合。先在「窗口与组合」里托管窗口。");
            return;
        }
        var style = ImGui.GetStyle();
        var buttonWidth = Math.Max(48f, ImGui.CalcTextSize("上移").X + style.FramePadding.X * 2 + 4f);
        foreach (var group in config.Groups.ToArray())
        {
            ImGui.PushID(group.Id);
            try
            {
                ImGui.Separator();
                ImGui.TextUnformatted(group.Title);
                var members = group.Members;
                if (members.Count == 0) { ImGui.TextDisabled("（空）"); continue; }

                // 切换组合时清掉上一组的拖动状态，避免序号套到新列表上。
                if (orderDragGroupId != group.Id) { orderDrag.Reset(); orderDragGroupId = group.Id; }

                var rowWidth = Math.Max(160f, ImGui.GetContentRegionAvail().X - buttonWidth * 2 - style.ItemSpacing.X * 2 - 4f);
                var rowRects = new List<TabRect>(members.Count);
                for (var i = 0; i < members.Count; i++)
                {
                    var member = members[i];
                    ImGui.PushID(i);
                    try
                    {
                        ImGui.Selectable($"{i + 1}. {MemberTitle(member)}", false, ImGuiSelectableFlags.None, new Vector2(rowWidth, 0));
                        var rectMin = ImGui.GetItemRectMin();
                        var rectMax = ImGui.GetItemRectMax();
                        rowRects.Add(new TabRect(rectMin.X, rectMin.Y, rectMax.X, rectMax.Y));
                        ImGui.SameLine();
                        if (i > 0 && ImGui.SmallButton("上移"))
                        {
                            (members[i - 1], members[i]) = (members[i], members[i - 1]);
                            group.ManualOrder = true;
                            Save();
                        }
                        if (i == 0) ImGui.TextDisabled("    ");
                        ImGui.SameLine();
                        if (i < members.Count - 1 && ImGui.SmallButton("下移"))
                        {
                            (members[i], members[i + 1]) = (members[i + 1], members[i]);
                            group.ManualOrder = true;
                            Save();
                        }
                    }
                    finally { ImGui.PopID(); }
                }

                // 拖动排序：按住时只记录落点，松手才移动一次，所以可以一次拖过任意多行。
                if (rowRects.Count > 0)
                {
                    var mouse = ImGui.GetIO().MousePos;
                    if (!orderDrag.Active)
                    {
                        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        {
                            var hit = ListDragController.HitTest(mouse.X, mouse.Y, rowRects);
                            if (hit >= 0) orderDrag.Begin(hit);
                        }
                    }
                    else if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    {
                        orderDrag.Track(mouse.X, mouse.Y, rowRects);
                    }
                    else
                    {
                        var (from, to) = orderDrag.End();
                        if (from >= 0 && to >= 0 && from < members.Count && to < members.Count)
                        {
                            ListDragController.MoveItem(members, from, to);
                            group.ManualOrder = true;
                            Save();
                            log.Information("选项卡顺序拖动：{From} → {To}，已保存：{Title}", from, to, group.Title);
                        }
                    }

                    // 落点提示：框出松手后会落到的位置。
                    if (orderDrag.Active && orderDrag.TargetIndex >= 0 && orderDrag.TargetIndex < rowRects.Count)
                    {
                        var target = rowRects[orderDrag.TargetIndex];
                        ImGui.GetWindowDrawList().AddRect(new Vector2(target.MinX, target.MinY), new Vector2(target.MaxX, target.MaxY), 0xFF00AAFF, 0f, ImDrawFlags.None, 2f);
                    }
                }
            }
            finally { ImGui.PopID(); }
        }
        ImGui.Separator();
        ImGui.TextWrapped("调整后立即生效，标签栏顺序会马上跟着变。也可以直接在游戏里按住标签左右拖动来换位。");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        commands.RemoveHandler("/windowfix");
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenMainUi -= Show;
        pi.UiBuilder.OpenConfigUi -= Show;
        pi.UiBuilder.HideUi -= HideGroups;
        pi.UiBuilder.ShowUi -= ShowGroups;
        framework.Update -= OnFrameworkUpdate;
        installerIcons.Dispose();
        manager?.Dispose();
    }
}
