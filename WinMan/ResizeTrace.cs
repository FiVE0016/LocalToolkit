using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace LocalToolkit.WinMan;

internal sealed unsafe class ResizeTrace : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    private readonly string? directory;
    private readonly IPluginLog log;
    private readonly WindowDiagnosticIds ids;
    private StreamWriter? writer;
    private DateTime until, nextBefore, nextEnd;
    public string Status { get; private set; } = "尚未记录缩放诊断";

    public ResizeTrace(string? directory, IPluginLog log, WindowDiagnosticIds ids)
    {
        this.directory = directory;
        this.log = log;
        this.ids = ids;
    }

    public void Start()
    {
        Dispose();
        if (directory == null) return;
        try
        {
            Directory.CreateDirectory(directory);
            var name = "resize-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jsonl";
            writer = new StreamWriter(Path.Combine(directory, name), false, new UTF8Encoding(false)) { AutoFlush = true };
            until = DateTime.UtcNow.AddSeconds(15); nextBefore = nextEnd = DateTime.MinValue;
            Status = "正在记录 15 秒：请拖动外层组合及原窗口边缘";
            log.Information("缩放诊断开始，文件 {File}", name);
        }
        catch (Exception ex) { Status = "诊断文件创建失败：" + ex.GetType().Name; log.Warning("缩放诊断未开始，错误类型 {ErrorType}", ex.GetType().Name); }
    }

    public void Capture(string phase, int suppressedRequests)
    {
        if (writer == null) return;
        try
        {
            var now = DateTime.UtcNow;
            if (now >= until || writer.BaseStream.Position > 4 * 1024 * 1024)
            {
                Dispose(); Status = "缩放诊断记录完成，可继续反馈现象"; return;
            }
            if (phase == "before") { if (now < nextBefore) return; nextBefore = now.AddMilliseconds(50); }
            else { if (now < nextEnd) return; nextEnd = now.AddMilliseconds(50); }
            var context = ImGui.GetCurrentContext();
            var io = ImGui.GetIO();
            var samples = new List<object>();
            var viewports = context.Viewports;
            for (var i = 1; i < viewports.Size && samples.Count < 16; i++)
            {
                var viewport = viewports[i];
                if (viewport.Handle == null) continue;
                ImGuiViewportPtr basic = &viewport.Handle->ImGuiViewport;
                var window = viewport.Window;
                var hwnd = (nint)basic.PlatformHandle;
                var hasClient = hwnd != 0 && GetClientRect(hwnd, out _);
                var client = default(NativeRect); var outer = default(NativeRect);
                if (hasClient) { GetClientRect(hwnd, out client); GetWindowRect(hwnd, out outer); }
                samples.Add(new
                {
                    id = ids.ImGuiId(basic.ID), pos = new[] { basic.Pos.X, basic.Pos.Y }, size = new[] { basic.Size.X, basic.Size.Y },
                    lastPlatformSize = new[] { viewport.LastPlatformSize.X, viewport.LastPlatformSize.Y },
                    requestSize = basic.PlatformRequestResize, requestMove = basic.PlatformRequestMove,
                    windowId = window.Handle == null ? 0 : ids.ImGuiId(window.ID),
                    windowSize = window.Handle == null ? null : new[] { window.SizeFull.X, window.SizeFull.Y },
                    border = window.Handle == null ? -1 : window.ResizeBorderHeld,
                    flags = window.Handle == null ? 0u : (uint)window.Flags,
                    clientSize = hasClient ? new[] { client.Right - client.Left, client.Bottom - client.Top } : null,
                    outerRect = hasClient ? new[] { outer.Left, outer.Top, outer.Right, outer.Bottom } : null,
                    dpi = hasClient ? GetDpiForWindow(hwnd) : 0,
                    monitor = viewport.PlatformMonitor,
                });
            }
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                time = DateTimeOffset.UtcNow.ToString("O"), phase, frame = context.FrameCount,
                mouse = new[] { io.MousePos.X, io.MousePos.Y }, left = ImGui.IsMouseDown(ImGuiMouseButton.Left),
                activeId = ids.ImGuiId(context.ActiveId), activeWindow = context.ActiveIdWindow.Handle == null ? 0 : ids.ImGuiId(context.ActiveIdWindow.ID),
                suppressedRequests, viewports = samples,
            }));
        }
        catch (Exception ex) { Dispose(); Status = "诊断记录停止：" + ex.GetType().Name; log.Warning("缩放诊断停止，窗口管理继续运行。错误类型 {ErrorType}", ex.GetType().Name); }
    }

    public void Dispose()
    {
        var previous = writer; writer = null;
        try { previous?.Dispose(); }
        catch (Exception ex) { log.Warning("关闭缩放诊断文件失败，错误类型 {ErrorType}", ex.GetType().Name); }
    }
}
