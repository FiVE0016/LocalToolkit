using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;

internal static unsafe partial class Program
{
    // Use real ImGui viewport selection and lifetime, but no Win32 windows or desktop input.
    static readonly HashSet<uint> shown = [];
    [UnmanagedCallersOnly] static void CreateViewport(ImGuiViewport* v) => v->PlatformUserData = v;
    [UnmanagedCallersOnly] static void ShowViewport(ImGuiViewport* v) => shown.Add(v->ID);
    [UnmanagedCallersOnly] static void DestroyViewport(ImGuiViewport* v)
    {
        shown.Remove(v->ID);
        v->PlatformUserData = null;
    }
    [UnmanagedCallersOnly] static void GetPos(ImGuiViewport* v, Vector2* value) => *value = v->Pos;
    [UnmanagedCallersOnly] static void GetSize(ImGuiViewport* v, Vector2* value) => *value = v->Size;
    [UnmanagedCallersOnly] static void SetGeometry(ImGuiViewport* v, Vector2 value) { }
    [UnmanagedCallersOnly] static void SetTitle(ImGuiViewport* v, byte* name) { }
    static readonly Dictionary<uint, float> opacity = [];
    [UnmanagedCallersOnly] static void SetOpacity(ImGuiViewport* v, float alpha) => opacity[v->ID] = alpha;
    [DllImport("cimgui.dll", EntryPoint = "ImGuiPlatformIO_Set_Platform_GetWindowPos")]
    static extern void RegisterGetPos(ImGuiPlatformIO* platform, delegate* unmanaged<ImGuiViewport*, Vector2*, void> callback);
    [DllImport("cimgui.dll", EntryPoint = "ImGuiPlatformIO_Set_Platform_GetWindowSize")]
    static extern void RegisterGetSize(ImGuiPlatformIO* platform, delegate* unmanaged<ImGuiViewport*, Vector2*, void> callback);

    static void TestSeparateViewports(Action createManager)
    {
        Run("Dispose");
        TestViewportSession(createManager, performance: false);
        TestViewportSession(createManager, performance: true);
    }

    static void TestViewportSession(Action createManager, bool performance)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        try
        {
            var io = ImGui.GetIO();
            io.DisplaySize = new(3440, 1440);
            io.DeltaTime = 1f / 60;
            io.IniFilename = null;
            io.Fonts.AddFontDefault();
            io.Fonts.Build();
            io.ConfigFlags |= ImGuiConfigFlags.DockingEnable | ImGuiConfigFlags.ViewportsEnable;
            io.BackendFlags |= ImGuiBackendFlags.PlatformHasViewports | ImGuiBackendFlags.RendererHasViewports;
            var platform = ImGui.GetPlatformIO();
            ref var monitors = ref platform.Monitors;
            monitors.EnsureCapacity(2);
            monitors.Resize(2);
            monitors[0] = new ImGuiPlatformMonitor(Vector2.Zero, io.DisplaySize, Vector2.Zero, io.DisplaySize, 1);
            monitors[1] = new ImGuiPlatformMonitor(new(-2560, 0), new(2560, 1600), new(-2560, 0), new(2560, 1600), 1);
            platform.PlatformCreateWindow = (delegate* unmanaged<ImGuiViewport*, void>)&CreateViewport;
            platform.PlatformDestroyWindow = (delegate* unmanaged<ImGuiViewport*, void>)&DestroyViewport;
            platform.PlatformShowWindow = (delegate* unmanaged<ImGuiViewport*, void>)&ShowViewport;
            platform.PlatformSetWindowPos = platform.PlatformSetWindowSize = (delegate* unmanaged<ImGuiViewport*, Vector2, void>)&SetGeometry;
            platform.PlatformSetWindowTitle = (delegate* unmanaged<ImGuiViewport*, byte*, void>)&SetTitle;
            platform.PlatformSetWindowAlpha = (delegate* unmanaged<ImGuiViewport*, float, void>)&SetOpacity;
            RegisterGetPos(platform.Handle, &GetPos);
            RegisterGetSize(platform.Handle, &GetSize);
            ImGui.GetMainViewport().Handle->PlatformUserData = context.Handle;
            createManager();
            Check(Read(config, "MultiMonitorPerformance") is false && Read(config, "SeparateViewports") is true,
                "multi-monitor performance is opt-in and preserves the independent-window default");
            // Start with the opposite shared value so disposal must restore it in both sessions.
            var originalNoMerge = performance;
            io.ConfigViewportsNoAutoMerge = originalNoMerge;
            Write(config, "MultiMonitorPerformance", performance);
            Run("Initialize");
            const string name = "Second display###Outside";
            const string ordinary = "Unmanaged settings###Inside";
            string[] overlays = ["PctWindow#BossMod", "PctWindow#AutoDuty"];
            const ImGuiWindowFlags overlayFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar |
                ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs |
                ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.AlwaysUseWindowPadding;
            void Tick(int count, bool drawMain = true)
            {
                for (var i = 0; i < count; i++)
                {
                    ImGui.NewFrame();
                    if ((io.ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0)
                        throw new Exception("Window manager disabled multi-viewport support");
                    if (drawMain)
                    {
                        foreach (var overlay in overlays)
                        {
                            // Pictomancy explicitly attaches its drawing surface to the game viewport.
                            ImGui.SetNextWindowViewport(ImGui.GetMainViewport().ID);
                            ImGui.SetNextWindowPos(Vector2.Zero);
                            ImGui.SetNextWindowSize(io.DisplaySize);
                            ImGui.Begin(overlay, overlayFlags);
                            ImGuiP.BringWindowToDisplayBack(ImGuiP.GetCurrentWindow());
                            ImGui.End();
                        }
                        ImGui.SetNextWindowPos(new Vector2(300, 150), ImGuiCond.FirstUseEver);
                        ImGui.SetNextWindowSize(new Vector2(480, 360), ImGuiCond.FirstUseEver);
                        ImGui.Begin(ordinary);
                        ImGui.TextUnformatted("Primary");
                        ImGui.End();
                    }
                    ImGui.SetNextWindowPos(new Vector2(-1600, 200), ImGuiCond.FirstUseEver);
                    ImGui.SetNextWindowSize(new Vector2(600, 400), ImGuiCond.FirstUseEver);
                    ImGui.Begin(name);
                    ImGui.TextUnformatted("Secondary");
                    ImGui.End();
                    ImGui.Render();
                    ImGui.UpdatePlatformWindows();
                    if (Read(mgr, "Error") is string message) throw new Exception(message);
                }
            }
            void CheckPrimary(bool separate, string stage)
            {
                Check(io.ConfigViewportsNoAutoMerge == separate, $"{stage} applies the expected merge policy");
                void CheckPlacement(string title, bool independent)
                {
                    var window = ImGuiP.FindWindowByName(title);
                    Check(window.Handle != null && window.Active && !window.Hidden && window.Viewport.Handle != null &&
                        window.ViewportOwned == independent && shown.Contains(window.ID) == independent &&
                        (window.Viewport.Handle->ImGuiViewport.ID == ImGui.GetMainViewport().ID) == !independent,
                        $"{stage} keeps {title} visible {(independent ? "independently" : "in the main viewport")}");
                }
                foreach (var overlay in overlays) CheckPlacement(overlay, false);
                CheckPlacement(ordinary, separate);
                Check(Read(mgr, "IndependentWindowCount") is int count && count == shown.Count,
                    $"{stage} counts only the independently displayed platform windows");
            }
            Tick(4);
            CheckPrimary(!performance, performance ? "performance startup" : "legacy startup");
            Check(shown.Count == (performance ? 1 : 2), "only the secondary window and any separate ordinary window need surfaces");
            Check(Read(mgr, "IndependentInsideGame") is int inside && inside == (performance ? 0 : 1) &&
                Read(mgr, "IndependentPixels") is long pixels && pixels == 600 * 400 + (performance ? 0 : 480 * 360),
                "inside count and combined dimensions exclude the game and its overlays");
            if (performance)
            {
                void Drag(float fromX, float toX)
                {
                    io.AddMousePosEvent(fromX, 158);
                    Tick(3);
                    io.AddMouseButtonEvent(0, true);
                    Tick(3);
                    io.AddMousePosEvent((fromX + toX) / 2, 158);
                    Tick(2);
                    io.AddMousePosEvent(toX, 158);
                    Tick(3);
                    io.AddMouseButtonEvent(0, false);
                    Tick(4);
                }
                var movable = ImGuiP.FindWindowByName(ordinary);
                Drag(360, -680);
                Check(movable.Pos.X + movable.Size.X < 0 && movable.ViewportOwned && shown.Contains(movable.ID) &&
                    Read(mgr, "IndependentWindowCount") is 2, "dragging onto the left screen creates a separate window");
                Drag(-680, 360);
                Check(movable.Pos.X > 0 && !movable.ViewportOwned && !shown.Contains(movable.ID) &&
                    Read(mgr, "IndependentWindowCount") is 1, "dragging back into the game releases the independent window");
            }
            var win = ImGuiP.FindWindowByName(name);
            var id = win.ID;
            Check(win.Pos.X < 0 && win.ViewportOwned && shown.Contains(id), "independent member has a platform window on the left display");
            Run("Import", id, null);
            Tick(4);
            var group = Groups[0]!;
            Check(shown.Contains(id), "visible group does not suppress the selected platform window");
            Run("Minimize", group);
            Tick(4);
            Check(!shown.Contains(id) && win.Hidden && win.Active, "collapsed member releases its platform window and keeps drawing");
            Check(Read(mgr, "IndependentWindowCount") is int collapsedCount && collapsedCount == shown.Count,
                "platform count excludes the collapsed member");
            Run("RevealWindow", name);
            Tick(4);
            Check(win.Pos.X < 0 && shown.Contains(id) && !win.Hidden, "expanding recreates the independent platform window on the left");
            if (!performance)
            {
                Write(config, "MultiMonitorPerformance", true);
                Tick(4);
                Check(!io.ConfigViewportsNoAutoMerge && Read(config, "SeparateViewports") is true && shown.Contains(id),
                    "enabling performance allows merging without rewriting the preference or losing the left display");
                // ImGui 1.88 can retain an existing platform window until its owner stops submitting it.
                Tick(4, drawMain: false);
                Tick(4);
                CheckPrimary(false, "reopening after enabling performance");
                Write(config, "MultiMonitorPerformance", false);
                Tick(4);
                CheckPrimary(true, "disabling performance");
                Check(Read(config, "SeparateViewports") is true && shown.Contains(id),
                    "disabling performance resumes the old preference and retains the left display");
            }
            else
            {
                Write(config, "SeparateViewports", false);
                Tick(4);
                Write(config, "MultiMonitorPerformance", false);
                Tick(4);
                Check(Read(config, "SeparateViewports") is false && !io.ConfigViewportsNoAutoMerge && shown.Contains(id),
                    "disabling performance also respects an existing automatic-merge preference");
                Write(config, "MultiMonitorPerformance", true);
                Write(config, "SeparateViewports", true);
                Tick(4);
                CheckPrimary(false, "resuming performance");
                Write(config, "HideToCorner", true);
                Run("Import", Id(ordinary), null);
                Tick(4);
                var primary = Groups[1]!;
                foreach (var mode in new[] { "Maximized", "Fullscreen" })
                {
                    Run("SetWindowMode", primary, Mode(mode));
                    Run("SetWindowMode", group, Mode(mode));
                    Tick(8);
                    var mainBar = ImGuiP.FindWindowByName((string)Read(primary, "NativeName")!);
                    var leftBar = ImGuiP.FindWindowByName((string)Read(group, "NativeName")!);
                    Check(Active(mainBar) && !mainBar.ViewportOwned && !ImGuiP.FindWindowByName(ordinary).ViewportOwned &&
                        Active(leftBar) && leftBar.Pos.X < 0 && shown.Contains(leftBar.ID) && shown.Contains(id) &&
                        Active(Expand(primary)) && !Expand(primary).ViewportOwned && Active(Expand(group)) &&
                        shown.Contains(Expand(group).ID) && shown.Count == 3 && Read(mgr, "IndependentWindowCount") is 3,
                        mode + " keeps the same toggle over the left bar and selected member");
                    var toggle = Expand(group);
                    Check(opacity.GetValueOrDefault(toggle.ID) is > 0.2f and < 0.8f &&
                        !opacity.ContainsKey(ImGui.GetMainViewport().ID), mode + " only detached toggle changes opacity");
                    Write(config, "CornerButtonHoverOnly", true); Tick(4);
                    Check(opacity.GetValueOrDefault(toggle.ID) is > 0 and < 0.01f && toggle.DrawList.VtxBuffer.Size == 0,
                        mode + " detached toggle hides pixels and retains a live surface outside hover");
                    Write(config, "CornerButtonHoverOnly", false); Tick(4);
                    Run("Minimize", primary);
                    Run("Minimize", group);
                    Tick(6);
                    Check(Active(Expand(primary)) && !Expand(primary).ViewportOwned && Active(Expand(group)) &&
                        Expand(group).Pos.X < 0 && shown.Contains(Expand(group).ID) && shown.Count == 1 &&
                        Read(mgr, "IndependentWindowCount") is 1 && Read(mgr, "IndependentInsideGame") is 0,
                        mode + " keeps both corner controls visible with only the left one independent");
                    Run("RevealWindow", ordinary);
                    Run("RevealWindow", name);
                    Tick(6);
                    Check(shown.Contains(id) && shown.Count == 3 && Active(Expand(primary)) && Active(Expand(group)) && shown.Contains(Expand(group).ID),
                        mode + " expands both groups back onto their own displays");
                }
                Run("Release", primary);
                Tick(4);
            }
            Run("SetHidden", true);
            Tick(4);
            Check(!shown.Contains(id), "global hide releases independent member window");
            Run("SetHidden", false);
            Run("Release", group);
            Tick(4);
            Check(shown.Contains(id) && Groups.Count == 0, "release restores owner visibility");
            Check(Read(config, "SeparateViewports") is true && Read(config, "MultiMonitorPerformance") is bool active && active == performance,
                "managing the group preserves both viewport preferences");
            Run("Dispose");
            Check(io.ConfigViewportsNoAutoMerge == originalNoMerge && (io.ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0,
                "unload restores the shared merge policy without disabling multi-viewport support");
        }
        finally
        {
            Run("Dispose");
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
            shown.Clear();
            opacity.Clear();
        }
    }
}
