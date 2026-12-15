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
    [DllImport("cimgui.dll", EntryPoint = "ImGuiPlatformIO_Set_Platform_GetWindowPos")]
    static extern void RegisterGetPos(ImGuiPlatformIO* platform, delegate* unmanaged<ImGuiViewport*, Vector2*, void> callback);
    [DllImport("cimgui.dll", EntryPoint = "ImGuiPlatformIO_Set_Platform_GetWindowSize")]
    static extern void RegisterGetSize(ImGuiPlatformIO* platform, delegate* unmanaged<ImGuiViewport*, Vector2*, void> callback);

    static void TestSeparateViewports(Action createManager)
    {
        Run("Dispose");
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        try
        {
            var io = ImGui.GetIO();
            io.DisplaySize = new(1920, 1080);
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
            RegisterGetPos(platform.Handle, &GetPos);
            RegisterGetSize(platform.Handle, &GetSize);
            ImGui.GetMainViewport().Handle->PlatformUserData = context.Handle;
            createManager();
            Run("Initialize");
            const string name = "Second display###Outside";
            void Tick(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    ImGui.NewFrame();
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
            Tick(4);
            var win = ImGuiP.FindWindowByName(name);
            var id = win.ID;
            Check(win.ViewportOwned && shown.Contains(id), "independent member has a platform window on the left display");
            Run("Import", id, null);
            Tick(4);
            var group = Groups[0]!;
            Check(shown.Contains(id), "visible group does not suppress the selected platform window");
            Run("Minimize", group);
            Tick(4);
            Check(!shown.Contains(id) && win.Hidden && win.Active, "collapsed member releases its platform window and keeps drawing");
            Run("RevealWindow", name);
            Tick(4);
            Check(shown.Contains(id) && !win.Hidden, "expanding recreates the independent platform window");
            Run("SetHidden", true);
            Tick(4);
            Check(!shown.Contains(id), "global hide releases independent member window");
            Run("SetHidden", false);
            Run("Release", group);
            Tick(4);
            Check(shown.Contains(id) && Groups.Count == 0, "release restores owner visibility");
        }
        finally
        {
            Run("Dispose");
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }
}
