using System.Numerics;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LocalToolkit.WinMan.Core;

namespace LocalToolkit.WinMan;

internal sealed unsafe partial class DockManager
{
    private readonly Configuration config;
    private readonly Action save;
    private readonly IPluginLog log;
    private readonly IDalamudPluginInterface? pi;
    private readonly IRenderDispatcher dispatcher;
    private readonly WindowCloseBridge? windowClose;
    private readonly BossRadarTabTitle? bossRadarTitle;
    internal string DutyName { get; set; } = DutyGuideTitle.Fallback;
    private string? lastGuideTitle;
    private readonly ImGuiContextHookCallback beforeCallback;
    private readonly ImGuiContextHookCallback afterCallback;
    private readonly ImGuiContextHookCallback endCallback;
    private readonly ImGuiContextHookCallback statsCallback;
    private readonly ResizeFeedbackGuard resizeGuard = new();
    private readonly ResizeTrace resizeTrace;
    private readonly TabDragController tabDrag = new();
    private string? tabDragGroupId;
    private uint memberResizeWindowId;
    private readonly HostTopMost hostTopMost = new();
    private readonly FrameStats frameStats = new();
    private bool memberDataChanged;
    private (ManagedMember Member, Vector2 Target, Vector2 Actual)? memberSizeInfo;
    private bool startupPending;
    private DateTime startupBeginAt;
    private DateTime startupDeadline;
    private DateTime nextStartupReport;
    private List<ManagedMember> startupMembers = new();
    private readonly StartupTrace startupTrace;
    internal WindowDiagnosticIds DiagnosticIds { get; } = new();

    /// <summary>组合整体允许的最小宽度。和拖右下角时的下限共用同一个数值。</summary>
    private const float MinGroupWidth = ResizeAbsorb.MinWidth;

    /// <summary>组合整体允许的最小总高度（含顶部条）。240 保证内容区至少 168 像素。</summary>
    private const float MinGroupHeight = ResizeAbsorb.MinHeight;

    /// <summary>守卫纠正之后静默一小段时间，避免和用户拖动、和其它纠正逻辑互相拉扯。</summary>
    private DateTime guardQuietUntil;

    // 本帧已摆好位置并允许显示的成员。原插件可能在布局之后才第一次提交窗口。
    private readonly HashSet<ManagedMember> presentedMembers = [];
    private readonly HashSet<nint> hiddenTooltipOwners = [];
    private const string AiWindowId = "###AI debug window";
    private long nextAiTitleRead;
    private (string? Title, bool? Running) aiTitle;
    private (bool Found, bool Same, bool? Running)? lastAiTitleDiagnostic;
    /// <summary>成员最小尺寸撑大组合的上次日志时间，限流用。</summary>
    private DateTime lastGrowLog;
    /// <summary>
    /// 启动闸门（只用于「游戏启动时加载本插件」这一场景）。
    ///
    /// 为什么需要它：原来「等齐再一起显示」是从「恢复动作完成」（约 3 秒）才开始生效的，
    /// 而组合主菜单和被选中的那个成员窗口在此之前就已经正常画出来了，于是启动界面上永远是
    /// 「先出来两个、两秒多之后其余的一起出来」。实测数据：主菜单和选中成员在 1.04 秒可见，
    /// 其余 8 个在 3.49 秒一起可见，差 2448 毫秒，差额正是「恢复动作要等成员插件加载」那一段。
    ///
    /// 现在改成从插件构造的第一帧就按住：主菜单不画、成员暂不显示，
    /// 直到恢复动作做完并且这次要恢复的窗口都真实渲染过，才一次性全部放出来。
    /// 游戏中重新启用插件（加载时已经登录）不走这条路径，保持原来的即时显示。
    /// </summary>
    private bool startupHold;
    private bool startupRestoreStarted;
    private DateTime startupHoldDeadline;
    private readonly ConcurrentQueue<Action> actions = new();
    private ManagedGroup[]? pendingGroupClose;
    private bool closingAllGroups;
    private const string GroupClosePopup = "确认解除组合###LocalToolkit.WinMan.ConfirmGroupClose";
    private uint beforeHook, afterHook, endHook, statsHook;
    private nint contextAddress;
    private volatile bool disposed;
    internal Func<bool> IsUnloading { get; init; } = static () => false;
    internal volatile bool LoggingOut;
    private volatile bool hidden;
    internal bool Hidden => hidden;
    private bool originalShift, originalSeparate, originalEdges, capturedIo, forceMonitorRefresh;
    private bool appliedShift, appliedSeparate, appliedEdges;
    private DateTime nextMonitorCheck;
    public string? Error { get; private set; }
    public bool Ready => beforeHook != 0 && afterHook != 0 && endHook != 0 && statsHook != 0 && Error == null;
    public int MonitorCount { get; private set; }
    public int MonitorRefreshes { get; private set; }
    public int SuppressedResizeRequests => resizeGuard.SuppressedRequests;
    public string ResizeTraceStatus => resizeTrace.Status;

    public DockManager(IDalamudPluginInterface pi, Configuration configuration, Action saveConfig, IPluginLog pluginLog,
        IGameInteropProvider interop)
        : this(configuration, saveConfig, pluginLog, new RenderDispatcher(pi), Path.Combine(pi.GetPluginConfigDirectory(), "diagnostics"))
    {
        this.pi = pi;
        windowClose = new WindowCloseBridge(interop, pluginLog, FilterMemberMouse);
        bossRadarTitle = new BossRadarTabTitle(pi);
    }

    internal DockManager(Configuration configuration, Action saveConfig, IPluginLog pluginLog, IRenderDispatcher renderDispatcher, string? diagnosticsDirectory = null)
    {
        config = configuration; save = saveConfig; log = pluginLog;
        // 不再硬锁卫月版本：只记录版本，真正可用性由 Initialize 的钩子安装结果决定。
        var version = typeof(IDalamudPlugin).Assembly.GetName().Version;
        log.Information("窗口管理：卫月版本 {Version}（能力探测模式）", version?.ToString() ?? "unknown");
        dispatcher = renderDispatcher;
        beforeCallback = BeforeFrame;
        afterCallback = AfterFrame;
        endCallback = EndFrame;
        statsCallback = AfterEndFrame;
        resizeTrace = new ResizeTrace(diagnosticsDirectory, log, DiagnosticIds);
        startupTrace = new StartupTrace(log, DiagnosticIds);
        // 时间轴从「插件构造」算起，日志里那一句「距插件构造 N 毫秒」用的就是它。
        startupBeginAt = DateTime.UtcNow;
        startupDeadline = startupBeginAt.AddSeconds(8);
        startupHoldDeadline = startupBeginAt.AddSeconds(20);
    }

    public void Initialize()
    {
        if (disposed || Error != null || beforeHook != 0) return;
        var imguiVersion = ImGui.GetVersion() ?? "unknown";
        // 不再硬锁 1.88：记录实际版本，钩子安装失败会在捕获后禁用功能。
        log.Information("窗口管理：ImGui 版本 {Version}", imguiVersion);
        dispatcher.MarkRenderThread();
        var context = ImGui.GetCurrentContext();
        if (context.Handle == null) return;
        contextAddress = (nint)context.Handle;
        var io = ImGui.GetIO();
        originalShift = io.ConfigDockingWithShift;
        originalSeparate = io.ConfigViewportsNoAutoMerge;
        originalEdges = io.ConfigWindowsResizeFromEdges;
        capturedIo = true;
        var before = new ImGuiContextHook(type: ImGuiContextHookType.NewFramePre, callback: beforeCallback);
        var after = new ImGuiContextHook(type: ImGuiContextHookType.NewFramePost, callback: afterCallback);
        var end = new ImGuiContextHook(type: ImGuiContextHookType.EndFramePre, callback: endCallback);
        var stats = new ImGuiContextHook(type: ImGuiContextHookType.EndFramePost, callback: statsCallback);
        beforeHook = ImGuiP.AddContextHook(context, ref before);
        afterHook = ImGuiP.AddContextHook(context, ref after);
        endHook = ImGuiP.AddContextHook(context, ref end);
        statsHook = ImGuiP.AddContextHook(context, ref stats);
        windowClose?.Initialize(contextAddress);
        if (windowClose?.Ready == true) log.Information("多屏窗口管理的成员关闭按钮已就绪。");
        log.Information("多屏窗口管理已准备，Dalamud {DalamudVersion} / ImGui {ImGuiVersion}。",
            typeof(IDalamudPlugin).Assembly.GetName().Version?.ToString() ?? "unknown", imguiVersion);
    }

    public void SetHidden(bool value) => hidden = value;
    public void RefreshMonitors() => forceMonitorRefresh = true;
    public void StartResizeTrace() => actions.Enqueue(resizeTrace.Start);
    public void SetWindowMode(ManagedGroup group, GroupWindowMode mode) => actions.Enqueue(() => SetWindowModeNow(group, mode));
    public void Minimize(ManagedGroup group) => actions.Enqueue(() =>
    {
        if (!config.Groups.Contains(group)) return;
        if (config.HideToCorner && group.WindowMode != GroupWindowMode.Normal)
        {
            group.PendingCollapse = true;
            return;
        }
        SetWindowModeNow(group, GroupWindowMode.Normal);
        group.Collapsed = true;
        group.PendingCollapse = true;
        save();
    });
    public void RevealWindow(string nativeName) => actions.Enqueue(() =>
    {
        var window = ImGuiP.FindWindowByName(nativeName);
        foreach (var group in config.Groups)
        {
            var member = group.Members.Find(m => RestoreMatch.WindowKey(m.NativeName).SequenceEqual(RestoreMatch.WindowKey(nativeName))
                || (window.Handle != null && m.WindowId == window.ID));
            if (member == null) continue;
            // 只有用户主动打开工具箱时才展开并切到该标签。兼容旧标题和首次绘制前的窗口。
            member.FavoritePending = false;
            group.SelectedMemberId = member.WindowId;
            group.PendingCollapse = false;
        }
        if (window.Handle != null) ImGuiP.SetWindowCollapsed(window, false, ImGuiCond.Always);
    });
    public void Import(uint id, ManagedGroup? target = null) => actions.Enqueue(() => ImportNow(id, target));
    public void Release(ManagedGroup group) => actions.Enqueue(() => RequestGroupClose(group));

    /// <summary>把单个成员移出组合：窗口放回它自己的位置并重新显示，组合其余成员不受影响。</summary>
    public void RemoveMember(ManagedGroup group, ManagedMember member) => actions.Enqueue(() => RemoveMemberNow(group, member));

    private void RemoveMemberNow(ManagedGroup group, ManagedMember member)
    {
        if (disposed || Error != null) return;
        if (!config.Groups.Contains(group) || !group.Members.Remove(member)) return;
        var window = ResolveWindow(member);
        if (window.Handle != null)
        {
            ImGuiP.SetWindowDock(window, 0, ImGuiCond.Always);
            ImGuiP.SetWindowPos(window, member.OriginalBounds.Position, ImGuiCond.Always);
            ImGuiP.SetWindowSize(window, member.OriginalBounds.Size, ImGuiCond.Always);
            ImGuiP.SetWindowCollapsed(window, member.OriginalCollapsed, ImGuiCond.Always);
        }
        if (group.SelectedMemberId == member.WindowId)
            group.SelectedMemberId = group.Members.Count > 0 ? group.Members[0].WindowId : 0;
        save();
        log.Information("[窗口管理] 已把 {Member} 移出 {Group}。", DiagnosticIds.LabelFor(member), DiagnosticIds.LabelFor(group));
    }
    public void RestoreAll() => actions.Enqueue(() => RequestGroupClose(null));

    private void RequestGroupClose(ManagedGroup? group)
    {
        if (pendingGroupClose != null || config.Groups.Count == 0 ||
            (group != null && !config.Groups.Contains(group))) return;

        // Freeze the exact set shown to the user. A second request cannot widen an open prompt.
        ManagedGroup[] groups = group == null ? config.Groups.ToArray() : [group];
        if (!config.ConfirmGroupClose)
        {
            foreach (var target in groups) ReleaseNow(target, true);
            return;
        }
        pendingGroupClose = groups;
        closingAllGroups = group == null;
        ImGui.OpenPopup(GroupClosePopup, ImGuiPopupFlags.NoOpenOverExistingPopup);
    }

    // Both OpenPopup and BeginPopupModal run at the same ID level in NewFramePost.
    // This also works when the toolbox settings window is closed or inside the target group.
    private void DrawGroupCloseConfirmation()
    {
        if (pendingGroupClose is not { } groups) return;
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f));
        var open = true;
        if (!ImGui.BeginPopupModal(GroupClosePopup, ref open, ImGuiWindowFlags.AlwaysAutoResize |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse))
        {
            pendingGroupClose = null;
            return;
        }
        try
        {
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 23);
            try
            {
                ImGui.TextUnformatted(closingAllGroups
                    ? $"确定解除全部 {groups.Length} 个组合吗？"
                    : $"确定解除组合「{groups[0].Title}」吗？");
                ImGui.TextUnformatted("将删除组合记录，并尝试把成员窗口还原到托管前的布局。");
            }
            finally { ImGui.PopTextWrapPos(); }
            var cancel = ImGui.Button("取消");
            ImGui.SetItemDefaultFocus();
            ImGui.SameLine();
            var confirm = ImGui.Button(closingAllGroups ? "解除全部组合" : "解除组合");
            cancel |= hidden || !open || ImGui.IsKeyPressed(ImGuiKey.Escape, false);
            if (!confirm && !cancel) return;
            pendingGroupClose = null;
            ImGui.CloseCurrentPopup();
            if (cancel) return;
        }
        finally { ImGui.EndPopup(); }
        foreach (var target in groups)
            if (config.Groups.Contains(target)) ReleaseNow(target, true);
    }

    /// <summary>清掉手动排序，回到按窗口标题首字母排序。</summary>
    public void Resort(ManagedGroup group) => actions.Enqueue(() => ResortNow(group));

    /// <summary>按当前成员顺序重新停靠，用于让设置界面里调整的顺序立即生效。</summary>
    public void Reattach(ManagedGroup group) => actions.Enqueue(() => ReattachNow(group));

    private void ReattachNow(ManagedGroup group)
    {
        if (!config.Groups.Contains(group)) return;
        // 重建会让选中的选项卡跳回第一个，先把当前选中的记下来，重建后恢复焦点。
        var node = ImGuiP.DockBuilderGetNode(group.DockId);
        if (node.Handle != null && node.SelectedTabId != 0)
        {
            var selected = ImGuiP.FindWindowByID(node.SelectedTabId);
            if (selected.Handle != null) group.PendingFocus = Name(selected);
        }
        ImGuiP.DockBuilderRemoveNode(group.DockId);
        foreach (var member in group.Members) member.Attached = false;
        group.Initialized = false;
        log.Debug("按当前成员顺序重新停靠：{Group}", DiagnosticIds.LabelFor(group));
    }

    private void SortAlphabetically(ManagedGroup group)
        => group.Members.Sort((a, b) => string.Compare(MemberTitle(a), MemberTitle(b), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// 把窗口标题反查成插件 InternalName。汉化后窗口标题是中文，
    /// 只比 InternalName 会全部失配，所以分三级：窗口 ID 含插件名 → 标题等于插件显示名 → 标题含插件名。
    /// </summary>
    private string ResolveOwner(string nativeName)
    {
        if (pi == null || RestoreMatch.TryGetDalamudCommand(nativeName, out _)) return string.Empty;
        var names = new List<RestoreMatch.PluginName>();
        foreach (var plugin in pi.InstalledPlugins)
        {
            if (plugin != null) names.Add(new RestoreMatch.PluginName(plugin.InternalName, plugin.Name));
        }
        return RestoreMatch.Match(nativeName, names) ?? string.Empty;
    }

    /// <summary>用户拖动选项卡后，把实际顺序写回成员列表并标记为手动顺序。</summary>
    private void TrackTabOrder(ManagedGroup group)
    {
        // 首帧刚 DockBuilderFinish，节点顺序尚未稳定，容易把初始排列误判成手动拖动。
        if (!group.Initialized) return;
        if (group.DockId == 0 || group.Members.Count < 2) return;
        var node = ImGuiP.DockBuilderGetNode(group.DockId);
        if (node.Handle == null) return;
        var actual = new List<uint>(group.Members.Count);
        var siblings = node.Windows;
        for (var i = 0; i < siblings.Size; i++)
        {
            var window = siblings[i];
            if (window.Handle == null) continue;
            if (group.Members.Any(m => m.WindowId == window.ID)) actual.Add(window.ID);
        }
        if (actual.Count < 2) return;
        var tracked = group.Members.Where(m => actual.Contains(m.WindowId)).Select(m => m.WindowId).ToList();
        if (tracked.SequenceEqual(actual)) return;

        var byId = group.Members.ToDictionary(m => m.WindowId);
        var reordered = new List<ManagedMember>(group.Members.Count);
        foreach (var id in actual)
            if (byId.TryGetValue(id, out var member) && !reordered.Contains(member)) reordered.Add(member);
        foreach (var member in group.Members)
            if (!reordered.Contains(member)) reordered.Add(member);
        group.Members.Clear();
        group.Members.AddRange(reordered);
        // 只有鼠标按住时产生的顺序变化才算「用户拖动」。程序自己重新停靠也会让顺序变，
        // 那种变化如果不区分，会把手动标记误打开，之后字母排序就永远被跳过。
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            group.ManualOrder = true;
            log.Debug("选项卡顺序已按手动拖动更新：{Group}", DiagnosticIds.LabelFor(group));
        }
        save();
    }

    /// <summary>
    /// 选项卡的显示顺序来自 DockNode 里的 TabBar.Tabs 列表（不是 DockNode.Windows）。
    /// 停靠完成后把 Tabs 按成员列表顺序重排，这样顺序才会真正反映到界面上。
    /// </summary>
    private void ReorderTabBar(ManagedGroup group)
    {
        if (group.DockId == 0 || group.Members.Count < 2) return;
        var node = ImGuiP.DockBuilderGetNode(group.DockId);
        if (node.Handle == null) return;
        var tabBar = node.Handle->TabBar;
        if (tabBar == null) return;
        var tabs = tabBar->Tabs;
        var count = tabs.Size;
        if (count < 2) return;

        var present = new HashSet<uint>();
        for (var i = 0; i < count; i++)
        {
            var window = tabs[i].Window;
            if (window != null) present.Add(window->ID);
        }
        var desired = new List<uint>(present.Count);
        foreach (var member in group.Members)
            if (present.Contains(member.WindowId) && !desired.Contains(member.WindowId))
                desired.Add(member.WindowId);
        if (desired.Count < 2) return;

        var ordered = true;
        for (var i = 0; i < desired.Count; i++)
        {
            var window = tabs[i].Window;
            if (window == null || window->ID != desired[i]) { ordered = false; break; }
        }
        if (ordered) return;

        for (var i = 0; i < desired.Count; i++)
        {
            var want = desired[i];
            var from = -1;
            for (var j = i; j < count; j++)
            {
                var window = tabs[j].Window;
                if (window == null || window->ID != want) continue;
                from = j;
                break;
            }
            if (from < 0 || from == i) continue;
            var temp = tabs[i];
            tabs[i] = tabs[from];
            tabs[from] = temp;
        }
        log.Debug("已按成员顺序整理选项卡栏：{Group}", DiagnosticIds.LabelFor(group));
    }

    /// <summary>清掉手动顺序，按字母重排并重新停靠。</summary>
    private void ResortNow(ManagedGroup group)
    {
        if (!config.Groups.Contains(group)) return;
        group.ManualOrder = false;
        SortAlphabetically(group);
        save();
        // 同一帧里「解除停靠 + 重新停靠」会让 ImGui 的停靠队列错乱（窗口弹出、布局散掉）。
        // 改为拆掉节点并清掉附加标记：下一帧 DockSpace 重建后，AttachPending 会按新顺序逐个重新停靠。
        ImGuiP.DockBuilderRemoveNode(group.DockId);
        foreach (var member in group.Members) member.Attached = false;
        group.Initialized = false;
        log.Debug("已恢复默认排序，下一帧重新停靠：{Group}", DiagnosticIds.LabelFor(group));
    }

    private void BeforeFrame(ImGuiContext* context, ImGuiContextHook* hook)
    {
        if (disposed || Error != null || (nint)context != contextAddress) return;
        try
        {
            if (IsUnloading()) return;
            var start = Stopwatch.GetTimestamp();
            dispatcher.MarkRenderThread();
            var io = ImGui.GetIO();
            var multi = (io.ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0;
            if (frameStats.BeginFrame(start, config, multi, hidden, IndependentWindowCount) is { } report)
                LogFrameReport(report, multi);
            memberSizeInfo = null;
            resizeTrace.Capture("before", resizeGuard.SuppressedRequests);
            resizeGuard.Process(context, config.GuardResizeFeedback);
            io.ConfigDockingWithShift = appliedShift = config.ShiftToDock;
            // 保留卫月的 ViewportsEnable，由 ImGui 按游戏窗口边界决定是否另建视口。
            io.ConfigViewportsNoAutoMerge = appliedSeparate = config.ForceSeparateWindows;
            io.ConfigWindowsResizeFromEdges = appliedEdges = config.ResizeFromEdges;
            if (forceMonitorRefresh || (config.RefreshMonitors && DateTime.UtcNow >= nextMonitorCheck))
            {
                forceMonitorRefresh = false;
                nextMonitorCheck = DateTime.UtcNow.AddSeconds(2);
                if (MonitorLayout.Refresh()) MonitorRefreshes++;
            }
            MonitorCount = ImGui.GetPlatformIO().Monitors.Size;
            frameStats.AddWork(Stopwatch.GetTimestamp() - start);
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void EndFrame(ImGuiContext* context, ImGuiContextHook* hook)
    {
        if (disposed || Error != null || (nint)context != contextAddress) return;
        try
        {
            if (IsUnloading()) return;
            var start = Stopwatch.GetTimestamp();
            ApplyMemberVisibility(context);
            resizeTrace.Capture("end", resizeGuard.SuppressedRequests);
            frameStats.AddWork(Stopwatch.GetTimestamp() - start);
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void AfterFrame(ImGuiContext* context, ImGuiContextHook* hook)
    {
        if (disposed || Error != null || (nint)context != contextAddress) return;
        try
        {
            // 卫月开始卸载后框架更新先停，渲染回调仍可能持续到本插件被卸载。
            if (IsUnloading()) return;
            var start = Stopwatch.GetTimestamp();
            while (actions.TryDequeue(out var action)) action();
            DrawGroupCloseConfirmation();
            if (config.Groups.Count == 0 && (startupPending || startupHold))
            {
                startupHold = startupPending = false;
                startupMembers.Clear();
            }
            // 只读诊断：必须放在 DrawGroup / UpdateMemberOpenState 之前。
            // 那两个函数会按窗口 ID 认回窗口，并顺便把成员记录里的名字改成窗口真名；
            // 放在它们后面就看不到「配置里的原名」了，而名字是否一致正是要查的东西。
            startupTrace.Tick(config.Groups);
            startupTrace.DumpUnmanagedWindows(config.Groups, ImGui.GetFrameCount());
            cornerSlots.Clear();
            // 不再使用 ImGui 停靠：组合窗口自己画标签栏、自己摆放成员窗口。
            presentedMembers.Clear();
            if (!hidden)
                foreach (var group in config.Groups.ToArray()) DrawGroup(group);
            PrepareMemberInput(context);
            // 启动整理、登出和全局隐藏期间不能靠窗口缺席推断关闭。
            if (!hidden && !startupHold && !startupPending && !LoggingOut && !IsUnloading()) UpdateMemberOpenState();
            if (memberDataChanged)
            {
                memberDataChanged = false;
                save();
            }
            frameStats.AddWork(Stopwatch.GetTimestamp() - start);
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void UpdateMemberOpenState()
    {
        var frame = ImGui.GetFrameCount();
        var now = ImGui.GetTime();
        foreach (var group in config.Groups)
        {
            foreach (var member in group.Members)
            {
                var window = ResolveWindow(member);
                var fromFavorites = member.FavoritePending;
                if (!member.ObserveRender(WasRecentlyRendered(window, frame), frame, now)) continue;
                memberDataChanged = true;
                if (member.RestoreOnStartup && !fromFavorites) group.SelectedMemberId = member.WindowId;
            }
        }
    }

    private static bool WasRecentlyRendered(ImGuiWindowPtr window, int frame)
        => window.Handle != null && window.LastFrameActive > 0 && window.LastFrameActive >= frame - 2;

    private static void KeepDockSpaceAlive(uint dockId)
    {
        // DockSpace calls GetCurrentWindow even for KeepAliveOnly. In NewFramePost
        // that is the implicit Debug window, and touching it makes an empty Debug
        // appear when ordinary UI dispatch is hidden. Preserve only our access;
        // any earlier or later real writes to the fallback still remain visible.
        var current = ImGui.GetCurrentContext().CurrentWindow;
        var fallback = current.Handle != null && current.IsFallbackWindow;
        var accessed = fallback && current.WriteAccessed;
        try { ImGui.DockSpace(dockId, Vector2.Zero, ImGuiDockNodeFlags.KeepAliveOnly); }
        finally { if (fallback) current.WriteAccessed = accessed; }
    }

    private void DrawGroup(ManagedGroup group)
    {
        // 启动阶段：组合主菜单也不画，仍让各插件提交窗口；
        // 等这次恢复的成员都画过一帧后，同一帧把组合和全部窗口一起放出来。
        // 不用固定秒数，判定依据是「窗口真的渲染过没有」。
        // 启动闸门：从插件构造的第一帧起就按住整个组合，直到「恢复动作做完」并且
        // 「这次要恢复的窗口都真实渲染过」才一起放出来。只在启动场景生效，见 startupHold 的说明。
        if (startupHold || startupPending)
        {
            if (!StartupGateOpen())
            {
                ObserveStartupMembers(group);
                return;
            }
            startupHold = false;
            startupPending = false;
            startupMembers.Clear();
            log.Information("成员窗口全部渲染完成，组合与窗口一次性显示（等待 {Seconds:F1} 秒，距插件构造 {Ms} 毫秒）。",
                (DateTime.UtcNow - startupBeginAt).TotalSeconds, startupTrace.ElapsedMs);
        }

        if (!Enum.IsDefined(group.WindowMode)) group.WindowMode = GroupWindowMode.Normal;
        if (group.PendingRecover)
        {
            group.PendingRecover = false;
            SetWindowModeNow(group, GroupWindowMode.Normal);
            var recover = group.PendingBounds ?? group.Bounds;
            var area = ScreenGeometry.SelectWorkArea(recover, MonitorLayout.WorkAreas());
            group.PendingBounds = ScreenGeometry.RecoverToWorkArea(recover, area, new Vector2(MinGroupWidth, MinGroupHeight));
        }
        // Keep the same corner window, ID and slot on both sides of a toggle.
        var cornerMode = config.HideToCorner && group.WindowMode != GroupWindowMode.Normal;
        if (cornerMode && (group.PendingCollapse ?? group.Collapsed))
        {
            CollapseToCorner(group);
            DrawCornerButton(group, collapsed: true);
            return;
        }
        if (group.CornerButtonVisible)
        {
            group.CornerButtonVisible = false;
            group.PendingCollapse ??= false;
        }
        var fullscreen = group.WindowMode == GroupWindowMode.Fullscreen;
        var style = ImGui.GetStyle();

        // 结构上的关键改动：组合窗口只占顶部一条（标题栏 + 控件行 + 标签行），
        // 不再覆盖成员区域。原因：SeparateViewports 打开时，每个插件窗口都是独立的
        // 操作系统级窗口；一个盖满内容区的容器必然压在成员窗口上面——既挡画面又吃掉点击，
        // 把它画成透明也只能让遮挡看不见。只要容器不覆盖成员区域，
        // 「遮挡」和「点不到」这两个问题就从结构上消失了。
        var stripHeight = group.StripHeight > 0 ? group.StripHeight : EstimateStripHeight(fullscreen);
        if (!group.Initialized)
        {
            ImGui.SetNextWindowPos(group.Bounds.Position, ImGuiCond.Once);
            ImGui.SetNextWindowSize(new Vector2(Math.Max(160, group.Bounds.Width), stripHeight), ImGuiCond.Once);
            ImGui.SetNextWindowCollapsed(group.Collapsed, ImGuiCond.Once);
        }
        if (group.WindowMode != GroupWindowMode.Normal)
        {
            // Select from the current bounds, so a changed/disconnected display is handled next frame.
            group.PendingBounds = MonitorLayout.WindowArea(group.Bounds, group.WindowMode == GroupWindowMode.Fullscreen);
        }
        else if (group.PendingBounds == null && memberResizeWindowId == 0 && !group.WasMoving)
        {
            // 窗口守卫：普通模式下组合整组必须完整落在某块屏幕的可用区域内，且不小于最小尺寸。
            // 拖动中、或已经有待应用的几何时不干预，避免和用户抢位置。
            GuardGroupBounds(group);
        }
        if (group.PendingBounds is { } requested)
        {
            ImGui.SetNextWindowPos(requested.Position, ImGuiCond.Always);
            group.Bounds = requested;
            group.PendingBounds = null;
        }
        if (group.PendingCollapse is { } collapse)
        {
            ImGui.SetNextWindowCollapsed(collapse, ImGuiCond.Always);
            group.PendingCollapse = null;
        }

        var open = true;
        const float paddingY = 2f;
        var borderSize = fullscreen ? 0f : style.WindowBorderSize;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(4f, paddingY));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, borderSize);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, fullscreen ? 0 : style.WindowRounding);

        // 条窗口尺寸固定：宽度跟组合区域走，高度只够放下标题栏和标签行。
        ImGui.SetNextWindowSize(new Vector2(Math.Max(160, group.Bounds.Width), stripHeight), ImGuiCond.Always);
        // 主菜单（标题栏 + 控制按钮 + 标签栏）要能正常被点到最前面。
        // 之前为了不遮挡成员窗口设了 NoBringToFrontOnFocus，副作用是副屏上任何窗口都能盖住它、
        // 点它也不会到前面。现在结构上它只占顶部一条，不会覆盖内容区，所以去掉这个限制。
        var flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
            | ImGuiWindowFlags.NoResize;
        if (group.WindowMode != GroupWindowMode.Normal) flags |= ImGuiWindowFlags.NoMove;
        if (fullscreen) flags |= ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse;
        if (cornerMode) flags |= ImGuiWindowFlags.NoCollapse;
        // ImGui's inner titlebar and the OS viewport decorations are separate.
        // Submit the class in every mode so restoring also clears our per-host override.
        var windowClass = new ImGuiWindowClass();
        windowClass.ViewportFlagsOverrideSet = fullscreen || cornerMode ? ImGuiViewportFlags.NoDecoration : ImGuiViewportFlags.None;
        ImGui.SetNextWindowClass(ref windowClass);
        if (group.WindowMode != GroupWindowMode.Normal)
            PreferGameViewport(group.Bounds.Position, new Vector2(Math.Max(160, group.Bounds.Width), stripHeight));
        // No native close hit box underneath the triangle, including on the double-click frame.
        var visible = cornerMode ? ImGui.Begin(group.NativeName, flags) : ImGui.Begin(group.NativeName, ref open, flags);
        try
        {
            var window = ImGuiP.GetCurrentWindow();
            LogStackOrderOnce(group, window.ID);
            UpdateHostTopMost(window);
            var collapsed = ImGui.IsWindowCollapsed();

            // 只同步位置：宽高由「尺寸」按钮和窗口模式决定，绝不能用窗口实际尺寸反写。
            // 之前用 window.SizeFull.X 覆盖宽度，会把「尺寸」按钮当帧的增量立刻抹掉，表现就是拉住又弹回。
            if (!ScreenGeometry.AreClose(new ScreenRect(window.Pos.X, window.Pos.Y, group.Bounds.Width, group.Bounds.Height), group.Bounds))
            {
                group.Bounds = new ScreenRect(window.Pos.X, window.Pos.Y, group.Bounds.Width, group.Bounds.Height);
                group.Dirty = true;
                group.LastGeometryChange = DateTime.UtcNow;
            }
            if (collapsed != group.Collapsed) { group.Collapsed = collapsed; group.Dirty = true; }

            if (visible && !collapsed)
            {
                DrawWindowControls(group);
                DrawTabBar(group);
                // 光标位于最后一行底边加行间距处，已经包含标题栏与顶部内边距。
                var controlsBottom = ImGui.GetCursorScreenPos().Y - style.ItemSpacing.Y;
                var measured = MathF.Ceiling(controlsBottom - window.Pos.Y + paddingY + borderSize);
                if (measured > 16 && Math.Abs(measured - group.StripHeight) > 0.5f) group.StripHeight = measured;

                var contentMin = new Vector2(group.Bounds.X, group.Bounds.Y + stripHeight);
                var contentSize = new Vector2(group.Bounds.Width, Math.Max(24, group.Bounds.Height - stripHeight));
                LayoutMembers(group, contentMin, contentSize);
            }
            else
            {
                // 折叠或被隐藏时，成员窗口也不能留在屏幕上。
                tabDrag.Reset();
            }
            var moving = ImGui.GetCurrentContext().MovingWindow;
            var isMoving = moving.Handle != null && moving.ID == window.ID;
            if (group.WindowMode == GroupWindowMode.Normal && group.WasMoving && !isMoving && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && config.SnapOnRelease && !collapsed)
            {
                var area = ScreenGeometry.SelectWorkArea(group.Bounds, MonitorLayout.WorkAreas());
                var snapped = ScreenGeometry.SnapToWorkArea(group.Bounds, area, Math.Clamp(config.SnapDistance, 0, 40));
                if (!ScreenGeometry.AreClose(group.Bounds, snapped)) group.PendingBounds = snapped;
            }
            group.WasMoving = isMoving;
            group.Initialized = true;
            if (group.Dirty && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && DateTime.UtcNow - group.LastGeometryChange > TimeSpan.FromMilliseconds(600))
            {
                group.Dirty = false; save();
            }
        }
        finally { ImGui.End(); ImGui.PopStyleVar(3); }
        // 兜底：鼠标已松开但这一帧没走到标签栏的提交分支（例如组合刚好被折叠），
        // 直接丢弃这次拖动，不让状态跨帧残留。
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && tabDrag.Active && tabDragGroupId == group.Id) tabDrag.Reset();
        if (cornerMode) DrawCornerButton(group, collapsed: false);
        if (!open) Release(group);
    }

    /// <summary>第一帧还没实测值时估算条高：标题栏（全屏时没有）+ 两行控件 + 上下内边距 + 边框。</summary>
    private static float EstimateStripHeight(bool fullscreen)
    {
        var style = ImGui.GetStyle();
        var titleBar = fullscreen ? 0f : ImGui.GetFontSize() + style.FramePadding.Y * 2;
        var row = ImGui.GetFrameHeight() + style.ItemSpacing.Y;
        return titleBar + row * 2 + 4f + style.WindowBorderSize * 2;
    }

    private readonly HashSet<string> stackLogged = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 诊断：ImGui 按上下文里的窗口数组顺序渲染，越靠后越在上层。
    /// 组合窗口必须排在成员窗口之前（更底层），否则又会盖住成员、吞掉点击。
    /// 每局第一次绘制时把真实顺序写进日志，用来确认「禁止点击置顶」确实生效。
    /// </summary>
    private void LogStackOrderOnce(ManagedGroup group, uint selfId)
    {
        if (!stackLogged.Add(group.Id)) return;
        var windows = ImGui.GetCurrentContext().Windows;
        var count = windows.Size;
        var self = -1;
        var members = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var id = windows[i].ID;
            if (id == selfId) self = i;
            else if (group.Members.Any(m => m.WindowId == id)) members.Add(i);
        }
        if (self < 0) return;
        var above = members.Count(position => position > self);
        log.Information("[多屏窗口管理] 层级诊断：组合窗口第 {Self}/{Total} 层，成员窗口在第 {Members} 层；位于组合上方的成员 {Above} 个。",
            self + 1, count, members.Count == 0 ? "无" : string.Join(",", members.Select(position => position + 1)), above);
    }

    /// <summary>组合窗口顶部自绘的标签栏。不再依赖 ImGui 的停靠选项卡，顺序完全由成员列表决定。</summary>
    private void DrawTabBar(ManagedGroup group)
    {
        if (group.Members.Count == 0) return;
        EnsureSelectedMember(group);

        // 换成另一个组合时，上一组的拖动状态作废，避免把序号套到新列表上。
        if (tabDragGroupId != group.Id) { tabDrag.Reset(); tabDragGroupId = group.Id; }

        // 只给「窗口确实存在」的成员建标签；memberIndexes 把标签序号映射回 Members 的下标。
        var members = group.Members.ToArray();
        var rects = new List<TabRect>(members.Length);
        var memberIndexes = new List<int>(members.Length);
        var style = ImGui.GetStyle();
        var rowWidth = ImGui.GetContentRegionAvail().X;
        var rowRight = ImGui.GetCursorScreenPos().X + rowWidth;
        var closeSize = ImGui.GetFrameHeight();
        const float closeGap = 1f;
        var first = true;
        var lastRight = rowRight;
        for (var i = 0; i < members.Length; i++)
        {
            var member = members[i];
            if (!member.RestoreOnStartup) continue;
            var window = ResolveWindow(member);
            if (window.Handle == null) continue;
            var tooltip = MemberTitle(member);
            var caption = tooltip;
            if (DutyGuideTitle.Matches(member.NativeName))
            {
                caption = tooltip + DutyGuideTitle.WindowId;
                if (lastGuideTitle != tooltip)
                {
                    lastGuideTitle = tooltip;
                    if (tooltip != DutyGuideTitle.Fallback)
                        log.Information("[窗口管理] 已按当前副本名称绘制 Daily 副本提示标签。");
                }
            }
            else if (member.NativeName.EndsWith(AiWindowId, StringComparison.OrdinalIgnoreCase))
                caption = ResolveAiTabCaption(member.NativeName, caption) + AiWindowId;
            else if (bossRadarTitle != null && member.NativeName.EndsWith(BossRadarTabTitle.WindowId, StringComparison.Ordinal))
            {
                tooltip = bossRadarTitle.Resolve(tooltip);
                caption = tooltip + BossRadarTabTitle.WindowId;
            }
            var canClose = windowClose?.Ready == true && window.HasCloseButton &&
                           (window.Flags & ImGuiWindowFlags.NoTitleBar) == 0;
            var closeWidth = canClose ? closeSize + closeGap : 0f;
            var preferredWidth = MathF.Ceiling(ImGui.CalcTextSize(caption, hideTextAfterDoubleHash: true).X + 2 * style.FramePadding.X);
            var labelWidth = Math.Clamp(preferredWidth, 1f, Math.Max(1f, rowWidth - closeWidth));
            if (!first && lastRight + style.ItemSpacing.X + labelWidth + closeWidth <= rowRight) ImGui.SameLine();
            first = false;
            var selected = group.SelectedMemberId == member.WindowId;
            if (selected) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.26f, 0.59f, 0.98f, 1f));
            ImGui.PushID(unchecked((int)member.WindowId));
            var selectedTab = ImGui.Button(caption, new Vector2(labelWidth, 0f));
            if (selectedTab)
            {
                group.SelectedMemberId = member.WindowId;
                save();
            }
            var rectMin = ImGui.GetItemRectMin();
            var rectMax = ImGui.GetItemRectMax();
            rects.Add(new TabRect(rectMin.X, rectMin.Y, rectMax.X, rectMax.Y));
            memberIndexes.Add(i);
            var clippedLabelHovered = labelWidth < preferredWidth && ImGui.IsItemHovered();
            lastRight = rectMax.X;
            if (canClose)
            {
                ImGui.SameLine(0f, closeGap);
                if (ImGui.Button("×##CloseWindow", new Vector2(closeSize, closeSize))) windowClose!.Request(window);
                lastRight = ImGui.GetItemRectMax().X;
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("关闭窗口");
            }
            if (clippedLabelHovered)
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(tooltip);
                ImGui.EndTooltip();
            }
            ImGui.PopID();
            if (selected) ImGui.PopStyleColor();
        }

        // 标签拖动排序：按住时只记录落点，松手才移动一次。拖动过程中顺序完全不变，
        // 所以不会出现「按下后每帧挪一格、一按就滑到最右」。
        if (rects.Count > 0)
        {
            var mouse = ImGui.GetIO().MousePos;
            if (!tabDrag.Active)
            {
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    var hit = TabDragController.HitTest(mouse.X, mouse.Y, rects);
                    if (hit >= 0) tabDrag.Begin(hit);
                }
            }
            else if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                tabDrag.Track(mouse.X, mouse.Y, rects);
            }
            else
            {
                var (from, to) = tabDrag.End();
                if (from >= 0 && to >= 0 && from < memberIndexes.Count && to < memberIndexes.Count)
                {
                    TabDragController.MoveItem(group.Members, memberIndexes[from], memberIndexes[to]);
                    group.ManualOrder = true;
                    save();
                    log.Information("选项卡拖动：{From} → {To}，已按手动顺序保存：{Group}", from, to, DiagnosticIds.LabelFor(group));
                }
            }

            // 落点提示：把鼠标当前指向的标签框出来，松手就会落到这里。
            if (tabDrag.Active && tabDrag.TargetIndex >= 0 && tabDrag.TargetIndex < rects.Count)
            {
                var target = rects[tabDrag.TargetIndex];
                var draw = ImGui.GetWindowDrawList();
                draw.AddRect(new Vector2(target.MinX, target.MinY), new Vector2(target.MaxX, target.MaxY), 0xFF00AAFF, 0f, ImDrawFlags.None, 2f);
            }
        }
    }

    /// <summary>选中的成员必须是当前存在的窗口，否则退回第一个可用的。</summary>
    private void EnsureSelectedMember(ManagedGroup group)
    {
        var selected = group.Members.Find(member => member.WindowId == group.SelectedMemberId && member.RestoreOnStartup);
        if (selected != null && ResolveWindow(selected).Handle != null) return;
        foreach (var member in group.Members)
        {
            if (!member.RestoreOnStartup) continue;
            var window = ResolveWindow(member);
            if (window.Handle == null) continue;
            group.SelectedMemberId = member.WindowId;
            return;
        }
        group.SelectedMemberId = 0;
    }

    /// <summary>
    /// 游戏窗口是前台时把主菜单置顶，失焦时恢复普通层级。
    /// 只在层级真的不一致时才调用系统接口，避免每帧强推引起闪烁。
    /// </summary>
    private void UpdateHostTopMost(ImGuiWindowPtr window)
    {
        // 只有组合窗口真正拥有独立平台窗口时才能置顶。
        // 关掉「副屏窗口独立」后，组合窗口画在主视口里，window.Viewport 指向主视口，
        // 而主视口的平台句柄就是游戏窗口本身——在那里调 SetWindowPos 会把整个游戏窗口设成置顶。
        // 1.2.5.6 就是这样导致「游戏窗口被永远置顶」的，这里必须挡掉。
        if (!window.ViewportOwned) return;
        var viewport = window.Viewport;
        if (viewport.Handle == null) return;
        var hwnd = (nint)viewport.Handle->ImGuiViewport.PlatformHandle;
        var topMost = HostTopMost.GameForeground();
        if (hostTopMost.Apply(hwnd, topMost))
            log.Information("主菜单层级：{Mode}", topMost ? "置顶（游戏在前台）" : "恢复普通");
    }

    /// <summary>
    /// 启动恢复窗口后调用：成员窗口全部出现之前先保持隐藏，到齐后一次性显示。
    /// 这样启动时看到的是「组合顶部条 → 内容区空一会儿 → 所有窗口同时出现」，而不是陆续出现。
    /// 只等这次真正恢复成功的成员（认不出的、插件不在的不算），最多等 8 秒。
    /// </summary>
    public void BeginStartupLayout(IEnumerable<ManagedMember> members)
    {
        startupMembers = members.ToList();
        startupRestoreStarted = true;
        startupPending = startupMembers.Count > 0;
        startupDeadline = DateTime.UtcNow.AddSeconds(8);
        log.Information("[启动诊断] ④恢复动作做完：这次要等 {Count} 个成员就绪（启动闸门{State}），距插件构造 {Ms} 毫秒。",
            startupMembers.Count, startupHold ? "已生效" : "未启用", startupTrace.ElapsedMs);
    }

    /// <summary>
    /// 是否启用启动闸门。只在「插件加载时游戏还没登录」（正常启动游戏）时启用；
    /// 游戏里用插件管理器重新启用插件时传 false，保持原来的即时显示，避免无故空白几秒。
    /// 这不是「等游戏登录」：不看登录什么时候完成，只看插件构造那一瞬间游戏是否已经登录。
    /// </summary>
    public void SetStartupHold(bool value) => startupHold = value && config.Groups.Count > 0;

    /// <summary>启动整理期间为真：主菜单不画、成员窗口在帧末隐藏。</summary>
    public bool StartupHoldActive => startupHold || startupPending;

    /// <summary>启动闸门能不能开了：能就一次性显示，不能就继续按住并等下一次检查。</summary>
    private bool StartupGateOpen()
    {
        // 恢复动作还没做完：先按住，最多 20 秒（兜底，不能让界面一直不出现）。
        if (startupHold && !startupRestoreStarted) return DateTime.UtcNow >= startupHoldDeadline;
        if (!startupPending) return true;
        return StartupReady();
    }

    /// <summary>窗口是否完整落在这一块区域里（允许 2 像素误差：多屏 DPI 缩放会让逻辑坐标与平台像素差 1~2 像素，容差过小会反复误判越界并回弹）。</summary>
    private static bool FitsInside(ScreenRect area, ScreenRect window) =>
        window.X >= area.X - 2f && window.Y >= area.Y - 2f
        && window.Right <= area.Right + 2f && window.Bottom <= area.Bottom + 2f;

    private static string FormatRect(ScreenRect rect) =>
        $"({rect.X:F0},{rect.Y:F0} {rect.Width:F0}×{rect.Height:F0})";

    /// <summary>
    /// 窗口守卫：组合整组必须完整落在一块屏幕的可用区域内，且不小于最小尺寸。
    /// 用户的要求是「整组必须完全在屏幕内」，所以这里是严格包含判断，不是「露出一点就算」。
    /// 只在真的越界或小于下限时纠正；纠正后 500 毫秒内不再重复，避免每帧把窗口拉来拉去。
    /// </summary>
    private void GuardGroupBounds(ManagedGroup group)
    {
        if (DateTime.UtcNow < guardQuietUntil) return;
        // 用户正在拖动（或刚松手 1.2 秒内）不纠正：DPI 缩放下平台尺寸回写会晚一两帧，
        // 此时强行「拉回」正是拖动后窗口跳回原位的直接原因。
        if (group.WasMoving) return;
        if ((DateTime.UtcNow - group.LastGeometryChange) < TimeSpan.FromMilliseconds(1200)) return;
        var current = group.Bounds;

        // 关掉「多显示器支持」之后，卫月只能在游戏窗口那一块画布里画界面。
        // 这时窗口一旦落到画布外就彻底看不见（连设置窗口都找不回来），
        // 所以这里不做「贴边」，直接对齐到游戏窗口左上角，保证一定能看到、能抓到。
        if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0)
        {
            var viewport = ImGui.GetMainViewport();
            if (viewport.Size.X <= 0 || viewport.Size.Y <= 0) return;
            var frame = new ScreenRect(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y);
            var fits = FitsInside(frame, current);
            var shortBy = current.Width < MinGroupWidth - 0.5f || current.Height < MinGroupHeight - 0.5f;
            if (fits && !shortBy) return;
            var width = Math.Min(Math.Max(current.Width, MinGroupWidth), frame.Width);
            var height = Math.Min(Math.Max(current.Height, MinGroupHeight), frame.Height);
            // 越界时贴到游戏窗口左上角；只是尺寸不够时保持原位，只补尺寸。
            var recovered = fits
                ? new ScreenRect(current.X, current.Y, width, height)
                : new ScreenRect(frame.X, frame.Y, width, height);
            ApplyGuard(group, current, recovered,
                fits ? "小于最小尺寸" : "落在游戏窗口外（多显示器支持已关闭）");
            return;
        }

        var areas = MonitorLayout.WorkAreas();
        if (areas.Count == 0) return;

        var tooSmall = current.Width < MinGroupWidth - 0.5f || current.Height < MinGroupHeight - 0.5f;
        var outside = true;
        foreach (var area in areas)
        {
            if (!FitsInside(area, current)) continue;
            outside = false;
            break;
        }
        if (!tooSmall && !outside) return;

        var target = ScreenGeometry.SelectWorkArea(current, areas);
        var recoveredMulti = ScreenGeometry.RecoverToWorkArea(current, target, new Vector2(MinGroupWidth, MinGroupHeight));
        ApplyGuard(group, current, recoveredMulti,
            outside && tooSmall ? "超出可视范围且小于最小尺寸" : outside ? "超出可视范围" : "小于最小尺寸");
    }

    /// <summary>把守卫算出来的新几何应用下去：同时写成「下一帧待应用的几何」，并静默 500 毫秒。</summary>
    private void ApplyGuard(ManagedGroup group, ScreenRect current, ScreenRect recovered, string reason)
    {
        if (ScreenGeometry.AreClose(recovered, current)) return;
        group.Bounds = recovered;
        group.PendingBounds = recovered;
        group.Dirty = true;
        group.LastGeometryChange = DateTime.UtcNow;
        guardQuietUntil = DateTime.UtcNow.AddMilliseconds(500);
        log.Information("[窗口守卫] 组合{Reason}，已拉回：{From} → {To}", reason, FormatRect(current), FormatRect(recovered));
    }

    // 原插件在 NewFramePost 之后调用 Begin，会重算 Hidden，并把越界的窗口拉回到
    // 露出缩放角的位置。EndFramePre 时插件逻辑已经执行，绘制和平台窗口列表尚未生成。
    // 下一次 Begin 自行恢复标志，无须改坐标或直接操作系统窗口。
    private void ApplyMemberVisibility(ImGuiContext* context)
    {
        hiddenTooltipOwners.Clear();
        foreach (var group in config.Groups)
        foreach (var member in group.Members)
        {
            if (!hidden && presentedMembers.Contains(member)) continue;
            var window = ResolveWindow(member);
            if (window.Handle == null || !window.Active || window.LastFrameActive != context->FrameCount) continue;
            HideForThisFrame(context, window, hiddenTooltipOwners);
        }

        // ACT 等窗口直接检测单元格坐标，NoInputs 不能阻止它们在本帧创建独立提示框。
        // 提示框不在 ChildWindows 中，按 Begin 时的调用者识别，避免误伤弹窗和其他标签。
        if (hiddenTooltipOwners.Count != 0)
        {
            var windows = ImGui.GetCurrentContext().Windows;
            for (var i = 0; i < windows.Size; i++)
            {
                var tip = windows[i];
                if ((tip.Flags & ImGuiWindowFlags.Tooltip) == 0 || !tip.Active ||
                    tip.LastFrameActive != context->FrameCount ||
                    !hiddenTooltipOwners.Contains((nint)tip.Handle->ParentWindowInBeginStack)) continue;
                HideForThisFrame(context, tip);
            }
        }

        // 仅处理 ImGui 隐式创建的兜底窗口，不按尺寸或位置猜测其他窗口的用途。
        var fallback = ImGuiP.FindWindowByName("Debug##Default");
        if (fallback.Handle != null && fallback.IsFallbackWindow && fallback.Active)
            HideForThisFrame(context, fallback);
    }

    private static void HideForThisFrame(ImGuiContext* context, ImGuiWindowPtr window, HashSet<nint>? owners = null)
    {
        owners?.Add((nint)window.Handle);
        window.Handle->Hidden = 1;
        window.Handle->Flags |= ImGuiWindowFlags.NoInputs;
        if (context->ActiveIdWindow == window.Handle && context->ActiveId != 0) ImGuiP.ClearActiveID();
        if (context->HoveredWindow == window.Handle) context->HoveredWindow = null;
        if (context->HoveredWindowUnderMovingWindow == window.Handle) context->HoveredWindowUnderMovingWindow = null;
        // 子窗口也可以生成独立提示。弹窗、模态框和它们自己的提示不跟随成员隐藏。
        var children = window.Handle->DC.ChildWindows;
        for (var i = 0; i < children.Size; i++)
        {
            ImGuiWindowPtr child = children[i];
            if (child.Handle == null || !child.Active || child.ParentWindow.Handle != window.Handle ||
                (child.Flags & (ImGuiWindowFlags.Popup | ImGuiWindowFlags.Tooltip | ImGuiWindowFlags.Modal)) != 0) continue;
            HideForThisFrame(context, child, owners);
        }
    }

    /// <summary>将选中成员摆到内容区，其余成员在帧末隐藏。</summary>
    private void LayoutMembers(ManagedGroup group, Vector2 min, Vector2 size)
    {
        if (size.X < 1 || size.Y < 1) return;
        foreach (var member in group.Members)
        {
            if (!member.RestoreOnStartup || member.WindowId != group.SelectedMemberId) continue;
            var window = ResolveWindow(member);
            if (window.Handle == null) continue;
            if (member.WindowId == group.SelectedMemberId)
            {
                var target = size;
                var resizing = false;
                if (config.AbsorbMemberResize) resizing = TryAbsorbMemberResize(group, member, window, min, size, out target);
                ImGui.SetWindowPos(member.NativeName, min, ImGuiCond.Always);
                // 拖右下角期间不写尺寸：写了就是和用户拖动抢，正是回弹的来源。
                if (!resizing) ImGui.SetWindowSize(member.NativeName, target, ImGuiCond.Always);
                // 成员窗口自己的最小尺寸约束比组合内容区大时，SetWindowSize 压不下去，内容会被裁成滚动。
                // 这里反过来把组合放大去迁就成员，而不是把成员压进内容区。
                var actualNow = window.SizeFull;
                var overflowX = actualNow.X > target.X + 2f;
                var overflowY = actualNow.Y > target.Y + 2f;
                if (!resizing && memberResizeWindowId == 0 && (overflowX || overflowY)
                    && DateTime.UtcNow - group.LastGrowAt > TimeSpan.FromMilliseconds(800))
                {
                    if (++group.GrowPendingFrames >= 2)
                    {
                        group.GrowPendingFrames = 0;
                        group.LastGrowAt = DateTime.UtcNow;
                        var grown = new ScreenRect(group.Bounds.X, group.Bounds.Y,
                            group.Bounds.Width + Math.Max(0f, actualNow.X - target.X),
                            group.Bounds.Height + Math.Max(0f, actualNow.Y - target.Y));
                        var area = ScreenGeometry.SelectWorkArea(grown, MonitorLayout.WorkAreas());
                        grown = ScreenGeometry.RecoverToWorkArea(grown, area, new Vector2(MinGroupWidth, MinGroupHeight));
                        if (!ScreenGeometry.AreClose(grown, group.Bounds, 2f))
                        {
                            group.Bounds = grown;
                            group.PendingBounds = grown;
                            group.Dirty = true;
                            group.LastGeometryChange = DateTime.UtcNow;
                            if (DateTime.UtcNow - lastGrowLog > TimeSpan.FromSeconds(30))
                            {
                                lastGrowLog = DateTime.UtcNow;
                                log.Information("[窗口守卫] 选中 {Member} 的最小尺寸（实际 {W:F0}×{H:F0}）大于组合内容区（{CW:F0}×{CH:F0}），组合放大到 {GW:F0}×{GH:F0}。",
                                    DiagnosticIds.LabelFor(member), actualNow.X, actualNow.Y, target.X, target.Y, grown.Width, grown.Height);
                            }
                        }
                        else if (DateTime.UtcNow - lastGrowLog > TimeSpan.FromSeconds(60))
                        {
                            lastGrowLog = DateTime.UtcNow;
                            log.Warning("[窗口守卫] 选中 {Member} 的最小尺寸（实际 {W:F0}×{H:F0}）超过当前工作区，组合保持现状，成员内容将滚动。",
                                DiagnosticIds.LabelFor(member), actualNow.X, actualNow.Y);
                        }
                    }
                }
                else if (group.GrowPendingFrames != 0)
                {
                    group.GrowPendingFrames = 0;
                }
                presentedMembers.Add(member);
                // 诊断用：把「我们要求的尺寸」和「窗口实际尺寸」都记下来，
                // 用来判断某些窗口（例如 Dalamud 设置）是不是被它自己的 SetNextWindowSize 覆盖了。
                if (config.LogFrameStats)
                    memberSizeInfo = (member, target, actualNow);
            }
        }
    }

    /// <summary>
    /// 用户拖成员窗口右下角调整大小时，把尺寸变化吸收进组合，并返回 true 表示「本帧不要写窗口尺寸」。
    ///
    /// 为什么不能靠 ImGui 的缩放柄状态判断：窗口独立模式下每个成员都是独立平台窗口，
    /// 缩放由 Windows 处理，ImGui 内部的缩放角不参与，ActiveId 永远不会命中。
    /// 所以这里改用几何判断：左键按下的那一帧，鼠标是否落在成员窗口右下角 24 像素内；
    /// 命中就认定这次拖动是「调右下角」，一直到松手都保持吸收。
    /// </summary>
    private bool TryAbsorbMemberResize(ManagedGroup group, ManagedMember member, ImGuiWindowPtr window, Vector2 min, Vector2 size, out Vector2 target)
    {
        target = size;
        if (group.WindowMode != GroupWindowMode.Normal) return false;
        // 换了选中成员：上一次的拖动状态作废，否则切回来会误当成还在拖。
        if (memberResizeWindowId != 0 && memberResizeWindowId != member.WindowId) memberResizeWindowId = 0;

        var mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (memberResizeWindowId == 0)
        {
            if (!mouseDown || !ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return false;
            var mouse = ImGui.GetIO().MousePos;
            var pressed = window.SizeFull;
            var right = window.Pos.X + pressed.X;
            var bottom = window.Pos.Y + pressed.Y;
            var inGrip = mouse.X >= right - 24f && mouse.X <= right + 12f
                && mouse.Y >= bottom - 24f && mouse.Y <= bottom + 12f;
            if (!inGrip) return false;
            memberResizeWindowId = member.WindowId;
            log.Information("开始拖动成员窗口右下角：{Member}（组合 {W}×{H}，窗口 {WW}×{WH}）",
                DiagnosticIds.LabelFor(member), group.Bounds.Width, group.Bounds.Height, pressed.X, pressed.Y);
        }

        var current = window.SizeFull;
        var changed = ResizeAbsorb.TryCompute(group.Bounds.Width, group.Bounds.Height, group.StripHeight,
            current.X, current.Y, out var newWidth, out var newHeight);
        if (changed)
        {
            group.Bounds = new ScreenRect(group.Bounds.X, group.Bounds.Y, newWidth, newHeight);
            group.Dirty = true;
            group.LastGeometryChange = DateTime.UtcNow;
            target = new Vector2(newWidth, Math.Max(24f, newHeight - group.StripHeight));
            return true;
        }

        // 尺寸已经和组合对齐才结束这次拖动。松手那一帧窗口尺寸可能还差一格，
        // 等它真正对上了再恢复「每帧写尺寸」，避免最后一下回弹。
        if (!mouseDown)
        {
            memberResizeWindowId = 0;
            return false;
        }
        return true;
    }

    /// <summary>启动阶段是否所有成员窗口都已经真实渲染过至少一帧。超时只作安全网，不是主要依据。</summary>
    private bool StartupReady()
    {
        if (startupMembers.Count == 0) return true;
        if (DateTime.UtcNow >= startupDeadline) return true;
        var waiting = 0;
        var frame = ImGui.GetFrameCount();
        foreach (var member in startupMembers)
        {
            var window = ResolveWindow(member);
            if (WasRecentlyRendered(window, frame))
                memberDataChanged |= member.ObserveRender(true, frame, ImGui.GetTime());
            if (!member.HasRendered) waiting++;
        }
        if (waiting == 0) return true;
        // 诊断：每 500 毫秒说一次「还在等谁」，否则日志里只有最后那句「一次性显示」，看不出卡在哪。
        if (DateTime.UtcNow >= nextStartupReport)
        {
            nextStartupReport = DateTime.UtcNow.AddMilliseconds(500);
            var labels = startupMembers.Where(member => !member.HasRendered).Select(member => DiagnosticIds.LabelFor(member));
            log.Information("[启动诊断] ③还在等 {Count}/{Total} 个窗口就绪：{Members}（距插件构造 {Ms} 毫秒）",
                waiting, startupMembers.Count, string.Join("、", labels), startupTrace.ElapsedMs);
        }
        return false;
    }

    /// <summary>等待插件首次提交窗口，隐藏期间也照常记录。</summary>
    private void ObserveStartupMembers(ManagedGroup group)
    {
        var frame = ImGui.GetFrameCount();
        foreach (var member in group.Members)
        {
            if (!member.RestoreOnStartup && !member.FavoritePending) continue;
            var window = ResolveWindow(member);
            if (window.Handle == null) continue;
            if (WasRecentlyRendered(window, frame))
                memberDataChanged |= member.ObserveRender(true, frame, ImGui.GetTime());
        }
    }

    internal string MemberTitle(ManagedMember member) =>
        DutyGuideTitle.Matches(member.NativeName) ? DutyName : DefaultTitle(member);

    internal static string DefaultTitle(ManagedMember member)
    {
        if (DutyGuideTitle.Matches(member.NativeName)) return DutyGuideTitle.Fallback;
        var title = member.NativeName.Split("###", 2, StringSplitOptions.None)[0].Trim();
        return title.Length > 0 ? title : member.NativeName;
    }

    private string ResolveAiTabCaption(string nativeTitle, string fallback)
    {
        // ImGui 可保留带固定 ### ID 的旧原生名字，BMR 的托管标题才跟随 AI 状态更新。
        var now = Environment.TickCount64;
        if (now >= nextAiTitleRead)
        {
            nextAiTitleRead = now + 200;
            aiTitle = ReadAiTitle();
        }

        var (managedTitle, running) = aiTitle;
        var caption = managedTitle is not null
            ? managedTitle[..^AiWindowId.Length].Trim()
            : running switch { true => "AI: 开", false => "AI: 关", null => fallback };
        var diagnostic = (Found: managedTitle is not null, Same: string.Equals(nativeTitle, managedTitle, StringComparison.Ordinal), Running: running);
        if (lastAiTitleDiagnostic is not { } previous || previous != diagnostic)
        {
            lastAiTitleDiagnostic = diagnostic;
            var behaviour = running switch { true => "有", false => "无", null => "未知" };
            log.Information("[AI标题诊断] 找到托管标题={Found}，与原生标题一致={Same}，Beh={Behaviour}",
                diagnostic.Found, diagnostic.Same, behaviour);
        }

        return caption;
    }

    private static (string? Title, bool? Running) ReadAiTitle()
    {
        try
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "BossModReborn") continue;
                var managerType = assembly.GetType("BossMod.AI.AIManager");
                if (managerType?.GetField("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not { } manager)
                    continue;

                var window = managerType.GetField("_wndAI", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(manager) as IWindow;
                var title = window?.WindowName;
                var state = managerType.GetField("Beh", BindingFlags.Public | BindingFlags.Instance);
                return (title?.EndsWith(AiWindowId, StringComparison.Ordinal) == true ? title : null,
                    state is null ? null : state.GetValue(manager) is not null);
            }
        }
        catch (Exception)
        {
            // BMR 卸载期间允许使用原来的窗口标题。
        }

        return default;
    }

    /// <summary>
    /// 只按 ImGui 窗口标识查找。可见标题可变，不能拿插件名或相似标题认领另一个窗口。
    /// </summary>
    private ImGuiWindowPtr ResolveWindow(ManagedMember member)
    {
        var expectedKey = RestoreMatch.WindowKey(member.NativeName);
        if (expectedKey.IsEmpty) return default;

        var window = ImGuiP.FindWindowByID(member.WindowId);
        var name = window.Handle != null ? Name(window) : string.Empty;
        if (!RestoreMatch.WindowKey(name).SequenceEqual(expectedKey))
        {
            // FindWindowByName also uses the stable ### identity after a visible title change.
            window = ImGuiP.FindWindowByName(member.NativeName);
            if (window.Handle == null) return default;
            name = Name(window);
            if (!RestoreMatch.WindowKey(name).SequenceEqual(expectedKey)) return default;
        }

        var previousId = member.WindowId;
        if (previousId != window.ID)
        {
            foreach (var group in config.Groups)
                if (group.Members.Exists(other => other != member && other.WindowId == window.ID))
                    return default;

            foreach (var group in config.Groups)
                if (previousId != 0 && group.SelectedMemberId == previousId && group.Members.Contains(member))
                    group.SelectedMemberId = window.ID;

            member.WindowId = window.ID;
            member.MissingLogged = false;
            memberDataChanged = true;
        }
        member.NativeName = name;
        return window;
    }

    /// <summary>成员窗口找不到时记一次警告，避免每帧刷屏。</summary>
    private void LogMissingMemberOnce(ManagedMember member)
    {
        if (member.MissingLogged) return;
        member.MissingLogged = true;
        log.Warning("找不到 {Member}，它可能以新标题重开，暂时不受组合管理。", DiagnosticIds.LabelFor(member));
    }

    private void SetWindowModeNow(ManagedGroup group, GroupWindowMode mode)
    {
        if (!config.Groups.Contains(group) || !Enum.IsDefined(mode) || group.WindowMode == mode) return;
        if (group.WindowMode == GroupWindowMode.Normal && mode != GroupWindowMode.Normal)
        {
            group.RestoreBounds = group.Bounds;
            group.RestoreCollapsed = group.Collapsed;
        }
        group.WindowMode = mode;
        if (mode == GroupWindowMode.Normal)
        {
            if (group.RestoreBounds is { } original)
            {
                group.Bounds = original;
                group.PendingBounds = original;
            }
            group.Collapsed = group.RestoreCollapsed;
            group.PendingCollapse = group.RestoreCollapsed;
            group.RestoreBounds = null;
        }
        else
        {
            group.Collapsed = false;
            group.PendingCollapse = false;
        }
        group.WasMoving = false;
        save();
    }

    private void DrawWindowControls(ManagedGroup group)
    {
        // The toolbar remains visible in borderless mode, giving it a reliable exit.
        ImGui.PushID("WindowControls");
        var corner = config.HideToCorner && group.WindowMode != GroupWindowMode.Normal;
        if (corner)
        {
            // Reserve space in the top left even in borderless mode, where there is no title bar.
            if (config.ExpandCorner == ExpandButtonCorner.TopLeft)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + CornerButtonSize() + ImGui.GetStyle().ItemSpacing.X);
        }
        else
        {
            if (ImGui.SmallButton("-##Minimize")) Minimize(group);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("最小化为标题栏");
            ImGui.SameLine();
        }
        if (ImGui.SmallButton(group.WindowMode == GroupWindowMode.Maximized ? "还原##Maximize" : "[]##Maximize"))
            SetWindowMode(group, group.WindowMode == GroupWindowMode.Maximized ? GroupWindowMode.Normal : GroupWindowMode.Maximized);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("最大化到当前屏幕工作区／还原");
        ImGui.SameLine();
        if (ImGui.SmallButton(group.WindowMode == GroupWindowMode.Fullscreen ? "退出全屏##Fullscreen" : "全屏##Fullscreen"))
            SetWindowMode(group, group.WindowMode == GroupWindowMode.Fullscreen ? GroupWindowMode.Normal : GroupWindowMode.Fullscreen);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("当前屏幕无边框全屏／还原");
        if (corner)
        {
            ImGui.SameLine(0, ImGui.GetStyle().ItemSpacing.X * 2.5f);
            ImGui.PushStyleColor(ImGuiCol.Button, 0xB444394Au);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, 0xFF56459Eu);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, 0xFF42317Cu);
            var close = ImGui.SmallButton("× 关闭组合##CloseGroup");
            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("解除组合并还原成员窗口");
            if (close) Release(group);
        }
        if (group.WindowMode == GroupWindowMode.Normal)
        {
            // 缩放：组合底边已经属于成员窗口，原生拖边框不适用，改为按住「尺寸」拖动。
            ImGui.SameLine();
            ImGui.SmallButton("尺寸##ResizeGrip");
            if (ImGui.IsItemActive())
            {
                var delta = ImGui.GetIO().MouseDelta;
                if (Math.Abs(delta.X) > 0.01f || Math.Abs(delta.Y) > 0.01f)
                {
                    group.Bounds = new ScreenRect(group.Bounds.X, group.Bounds.Y,
                        Math.Max(160, group.Bounds.Width + delta.X),
                        Math.Max(160, group.Bounds.Height + delta.Y));
                    group.Dirty = true;
                    group.LastGeometryChange = DateTime.UtcNow;
                    // 立即把条窗口宽度改到新值，避免拖动时视觉落后一帧。
                    ImGui.SetWindowSize(group.NativeName, new Vector2(group.Bounds.Width, ImGui.GetWindowSize().Y), ImGuiCond.Always);
                }
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("按住拖动调整组合大小：向右下变大，向左上变小");

            // 拖动：顶部条被按钮和标签占满，几乎没有可拖的空白，ImGui 原生拖动没地方下手。
            // 这里补一条可拖区域，按住即可整体移动（条窗口不动的话，成员窗口也跟不过去）。
            ImGui.SameLine();
            var dragSize = new Vector2(Math.Max(24f, ImGui.GetContentRegionAvail().X), ImGui.GetFrameHeight());
            ImGui.InvisibleButton("##DragBar", dragSize);
            if (ImGui.IsItemActive())
            {
                var delta = ImGui.GetIO().MouseDelta;
                if (Math.Abs(delta.X) > 0.01f || Math.Abs(delta.Y) > 0.01f)
                {
                    group.Bounds = new ScreenRect(group.Bounds.X + delta.X, group.Bounds.Y + delta.Y, group.Bounds.Width, group.Bounds.Height);
                    group.Dirty = true;
                    group.LastGeometryChange = DateTime.UtcNow;
                    ImGui.SetWindowPos(group.NativeName, group.Bounds.Position, ImGuiCond.Always);
                }
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("按住拖动移动整个组合");
        }
        ImGui.PopID();
    }

    public List<WindowCandidate> Candidates()
    {
        var result = new List<WindowCandidate>();
        if (!Ready) return result;
        var windows = ImGui.GetCurrentContext().Windows;
        for (var i = 0; i < windows.Size; i++)
        {
            var window = windows[i];
            if (!CanManage(window)) continue;
            if (config.Groups.Any(g => g.Members.Any(m => m.WindowId == window.ID))) continue;
            var name = Name(window);
            var title = DutyGuideTitle.Matches(name) ? DutyName : name.Split("##", 2, StringSplitOptions.None)[0];
            if (string.IsNullOrWhiteSpace(title)) continue;
            var tabs = window.DockNode.Handle == null ? 1 : window.DockNode.Windows.Size;
            result.Add(new WindowCandidate(window.ID, name, title, tabs));
        }
        return result.OrderBy(x => x.Title, StringComparer.CurrentCulture).ToList();
    }

    private static string Name(ImGuiWindowPtr window) => Marshal.PtrToStringUTF8((nint)window.Name) ?? string.Empty;

    private static bool CanManage(ImGuiWindowPtr window)
    {
        if (window.Handle == null || window.Name == null || window.NameBufLen is <= 0 or > 8192 || !(window.Active || window.WasActive)) return false;
        if (window.IsFallbackWindow) return false;
        // BeginDocked marks normal docked tabs as ChildWindow. Only actual nested children lack their own DockNode.
        if ((window.Flags & ImGuiWindowFlags.ChildWindow) != 0 && window.DockNode.Handle == null) return false;
        const ImGuiWindowFlags excluded = ImGuiWindowFlags.Tooltip | ImGuiWindowFlags.Popup | ImGuiWindowFlags.Modal
            | ImGuiWindowFlags.ChildMenu | ImGuiWindowFlags.DockNodeHost | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoMouseInputs;
        if ((window.Flags & excluded) != 0 || window.WindowClass.ClassId != 0) return false;
        // A split tree cannot be restored from a single leaf snapshot. Leave such layouts with their owner.
        if (window.DockNode.Handle != null && window.DockNode.ParentNode.Handle != null) return false;
        if (window.DockNode.Handle == null && (window.Flags & ImGuiWindowFlags.NoMove) != 0) return false;
        // Only the outer containers must stay independent; the management UI is an ordinary eligible tab.
        return !Name(window).Contains("###LocalToolkit.WinMan.Host.", StringComparison.Ordinal);
    }

    private void ImportNow(uint id, ManagedGroup? target)
    {
        var selected = ImGuiP.FindWindowByID(id);
        if (!CanManage(selected)) return;
        var windows = new List<uint>();
        if (selected.DockNode.Handle != null)
        {
            var siblings = selected.DockNode.Windows;
            for (var i = 0; i < siblings.Size; i++) if (CanManage(siblings[i])) windows.Add(siblings[i].ID);
        }
        else windows.Add(selected.ID);
        var original = selected.DockNode.Handle == null
            ? new ScreenRect(selected.Pos.X, selected.Pos.Y, selected.SizeFull.X, selected.SizeFull.Y)
            : new ScreenRect(selected.DockNode.Pos.X, selected.DockNode.Pos.Y, selected.DockNode.Size.X, selected.DockNode.Size.Y);
        var area = ScreenGeometry.SelectWorkArea(original, MonitorLayout.WorkAreas());
        if (target != null && !config.Groups.Contains(target)) return;
        var group = target ?? new ManagedGroup
        {
            Title = $"窗口组合 {config.Groups.Count + 1}",
            Bounds = ScreenGeometry.RecoverToWorkArea(new ScreenRect(original.X, original.Y, original.Width, original.Height + 30), area, new Vector2(MinGroupWidth, MinGroupHeight)),
        };
        foreach (var windowId in windows.Distinct())
        {
            var window = ImGuiP.FindWindowByID(windowId);
            if (!CanManage(window)) continue;
            var dock = window.DockNode;
            var nativeName = Name(window);
            if (config.Groups.Any(g => g.Members.Exists(member => member.WindowId == windowId
                || RestoreMatch.WindowKey(member.NativeName).SequenceEqual(RestoreMatch.WindowKey(nativeName))))) continue;
            group.Members.Add(new ManagedMember
            {
                WindowId = window.ID, NativeName = nativeName, OriginalDockId = window.DockId,
                OriginalDockFlags = dock.Handle == null ? 0 : (uint)dock.LocalFlags,
                OriginalDockOrder = window.DockOrder,
                OriginalBounds = new ScreenRect(window.Pos.X, window.Pos.Y, window.SizeFull.X, window.SizeFull.Y),
                OriginalCollapsed = window.Collapsed,
                OriginalDockBounds = dock.Handle == null ? default : new ScreenRect(dock.Pos.X, dock.Pos.Y, dock.Size.X, dock.Size.Y),
                OwnerInternalName = ResolveOwner(nativeName),
            });
        }
        if (group.Members.Count == 0) return;
        if (target == null) config.Groups.Add(group);
        group.PendingCollapse = false;
        save();
        log.Information("创建窗口组合 {Group}，收纳 {Count} 个窗口。", DiagnosticIds.LabelFor(group), group.Members.Count);
    }

    private void AttachPending(ManagedGroup group)
    {
        var changed = false;
        foreach (var member in group.Members)
        {
            if (member.Attached) continue;
            var window = ResolveWindow(member);
            if (!CanManage(window)) continue;
            member.NativeName = Name(window);
            ImGuiP.DockBuilderDockWindow(member.NativeName, group.DockId);
            member.Attached = true; member.UndockedFrames = 0; changed = true;
        }
        if (changed) ImGuiP.DockBuilderFinish(group.DockId);
    }

    private void TrackManualUndock(ManagedGroup group)
    {
        foreach (var member in group.Members.ToArray())
        {
            if (!member.Attached) continue;
            var window = ResolveWindow(member);
            if (window.Handle == null || !(window.Active || window.WasActive)) continue;
            if (BelongsTo(window, group.DockId)) { member.UndockedFrames = 0; continue; }
            if (++member.UndockedFrames < 3) continue;
            group.Members.Remove(member); save();
        }
    }

    private static bool BelongsTo(ImGuiWindowPtr window, uint dockId)
    {
        if (dockId == 0) return false;
        var node = window.DockNode.Handle != null ? window.DockNode : ImGuiP.DockBuilderGetNode(window.DockId);
        for (var depth = 0; node.Handle != null && depth < 32; depth++, node = node.ParentNode)
            if (node.ID == dockId) return true;
        return false;
    }

    private void ReleaseNow(ManagedGroup group, bool remove)
    {
        // 不再依赖 Attached 标记：现在没有停靠，所有成员都要按原始状态还原。
        var restore = group.Members.ToList();
        if (group.DockId != 0) ImGuiP.DockBuilderRemoveNode(group.DockId);
        foreach (var originalGroup in restore.Where(m => m.OriginalDockId != 0).GroupBy(m => m.OriginalDockId))
        {
            var first = originalGroup.First();
            // Empty automatic node IDs are recycled. The old ID is only a grouping key;
            // allocating a fresh node avoids merging into an unrelated, newly created group.
            var restoredNode = ImGuiP.DockBuilderAddNode(0, (ImGuiDockNodeFlags)first.OriginalDockFlags);
            ImGuiP.DockBuilderSetNodePos(restoredNode, first.OriginalDockBounds.Position);
            ImGuiP.DockBuilderSetNodeSize(restoredNode, first.OriginalDockBounds.Size);
            foreach (var member in originalGroup.OrderBy(m => m.OriginalDockOrder))
            {
                var window = ResolveWindow(member);
                ImGuiP.DockBuilderDockWindow(window.Handle != null ? Name(window) : member.NativeName, restoredNode);
            }
            ImGuiP.DockBuilderFinish(restoredNode);
        }
        foreach (var member in restore.Where(m => m.OriginalDockId == 0))
        {
            var window = ResolveWindow(member);
            if (window.Handle == null) continue;
            // Closed tabs can retain DockId after their node is removed. Explicitly clear it
            // so reopening a formerly standalone window cannot recreate an abandoned group.
            ImGuiP.SetWindowDock(window, 0, ImGuiCond.Always);
            ImGuiP.SetWindowPos(window, member.OriginalBounds.Position, ImGuiCond.Always);
            ImGuiP.SetWindowSize(window, member.OriginalBounds.Size, ImGuiCond.Always);
            ImGuiP.SetWindowCollapsed(window, member.OriginalCollapsed, ImGuiCond.Always);
        }
        foreach (var member in group.Members) { member.Attached = false; member.UndockedFrames = 0; }
        group.Initialized = false;
        if (remove) { config.Groups.Remove(group); save(); }
    }

    private void RestoreIo()
    {
        if (!capturedIo) return;
        var io = ImGui.GetIO();
        if (io.ConfigDockingWithShift == appliedShift) io.ConfigDockingWithShift = originalShift;
        if (io.ConfigViewportsNoAutoMerge == appliedSeparate) io.ConfigViewportsNoAutoMerge = originalSeparate;
        if (io.ConfigWindowsResizeFromEdges == appliedEdges) io.ConfigWindowsResizeFromEdges = originalEdges;
        capturedIo = false;
    }

    private void Fail(Exception ex)
    {
        Error = "窗口管理已停止，" + DiagnosticPrivacy.Error(ex);
        log.Error("多屏窗口管理回调停止，正在恢复组合。错误类型 {ErrorType}", ex.GetBaseException().GetType().Name);
        try
        {
            windowClose?.Dispose();
            foreach (var group in config.Groups.ToArray()) ReleaseNow(group, false);
            RestoreIo();
            resizeTrace.Dispose();
        }
        catch (Exception cleanup) { log.Error("恢复窗口组合失败，请停用插件并重新打开相关窗口。错误类型 {ErrorType}", cleanup.GetBaseException().GetType().Name); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (beforeHook == 0 && afterHook == 0 && endHook == 0 && statsHook == 0) return;
        _ = dispatcher.Run(() =>
        {
            windowClose?.Dispose();
            var context = ImGui.GetCurrentContext();
            if ((nint)context.Handle != contextAddress) return;
            if (beforeHook != 0) ImGuiP.RemoveContextHook(context, beforeHook);
            if (afterHook != 0) ImGuiP.RemoveContextHook(context, afterHook);
            if (endHook != 0) ImGuiP.RemoveContextHook(context, endHook);
            if (statsHook != 0) ImGuiP.RemoveContextHook(context, statsHook);
            beforeHook = afterHook = endHook = statsHook = 0;
            try
            {
                foreach (var group in config.Groups.ToArray()) ReleaseNow(group, false);
                RestoreIo();
                resizeTrace.Dispose();
                if (IsUnloading())
                {
                    var members = config.Groups.SelectMany(group => group.Members).ToArray();
                    log.Information("[多屏窗口管理] 卫月退出，停止记录开关。开启 {Open}/{Total} 个窗口，常用共 {Favorites} 个。",
                        members.Count(member => member.RestoreOnStartup), members.Length, members.Count(member => member.Favorite));
                }
                else save();
            }
            catch (Exception ex) { log.Error("多屏窗口管理卸载恢复失败，错误类型 {ErrorType}", ex.GetBaseException().GetType().Name); }
            GC.KeepAlive(beforeCallback); GC.KeepAlive(afterCallback); GC.KeepAlive(endCallback);
            GC.KeepAlive(statsCallback);
        }).ContinueWith(task => { if (task.IsFaulted) log.Error("多屏窗口管理清理任务失败，错误类型 {ErrorType}", task.Exception!.GetBaseException().GetType().Name); }, TaskScheduler.Default);
    }
}
