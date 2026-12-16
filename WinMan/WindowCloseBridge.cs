using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace LocalToolkit.WinMan;

internal sealed unsafe partial class WindowCloseBridge(IGameInteropProvider interop, IPluginLog log, Func<byte, byte> filterMouse) : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte BeginWindow(byte* name, bool* open, ImGuiWindowFlags flags);

    private Hook<BeginWindow>? begin;
    private nint contextAddress;
    private int renderThread;
    private CloseRequest? pending;
    private volatile bool disposed;

    private readonly record struct CloseRequest(nint Window, uint WindowId, int LastFrame);

    internal bool Ready => !disposed && begin?.IsEnabled == true;

    internal void Initialize(nint context)
    {
        if (disposed || begin != null || context == 0)
            return;

        try
        {
            var library = GetModuleHandle("cimgui.dll");
            if (library == 0 || !NativeLibrary.TryGetExport(library, "igBegin", out var address))
                throw new NotSupportedException("找不到已加载的 ImGui 窗口入口。");

            contextAddress = context;
            renderThread = Environment.CurrentManagedThreadId;
            begin = interop.HookFromAddress<BeginWindow>(address, OnBegin);
            begin.Enable();
            InitializeMouse(library);
        }
        catch (Exception error)
        {
            begin?.Dispose();
            begin = null;
            log.Warning(error, "组合选项卡的关闭入口暂不可用。");
        }
    }

    internal void Request(ImGuiWindowPtr window)
    {
        if (!Ready || renderThread != Environment.CurrentManagedThreadId || window.Handle == null || !window.HasCloseButton)
            return;

        var context = ImGui.GetCurrentContext();
        if ((nint)context.Handle == contextAddress)
            pending = new((nint)window.Handle, window.ID, context.FrameCount + 1);
    }

    private byte OnBegin(byte* name, bool* open, ImGuiWindowFlags flags)
    {
        var result = begin!.OriginalDisposeSafe(name, open, flags);
        if (disposed || renderThread != Environment.CurrentManagedThreadId || pending is not { } request)
            return result;

        var context = ImGui.GetCurrentContext();
        if ((nint)context.Handle != contextAddress)
            return result;
        if (context.FrameCount > request.LastFrame)
        {
            pending = null;
            return result;
        }

        var window = context.CurrentWindow;
        if (open != null && (nint)window.Handle == request.Window && window.ID == request.WindowId)
        {
            // The title-bar X writes this same value. The window owner still handles its own close lifecycle.
            pending = null;
            *open = false;
        }
        return result;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pending = null;
        DisposeMouse();
        begin?.Dispose();
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string moduleName);
}
