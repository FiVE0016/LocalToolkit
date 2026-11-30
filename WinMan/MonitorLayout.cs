using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using LocalToolkit.WinMan.Core;

namespace LocalToolkit.WinMan;

internal static class MonitorLayout
{
    private delegate bool EnumCallback(nint monitor, nint dc, nint rectangle, nint data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint dc, nint rectangle, EnumCallback callback, nint data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }

    public static List<ImGuiPlatformMonitor> Read()
    {
        var values = new List<(bool Primary, ImGuiPlatformMonitor Monitor)>();
        EnumCallback callback = (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref info)) return true;
            var rect = info.Monitor;
            var work = info.Work;
            if (rect.Right <= rect.Left || rect.Bottom <= rect.Top || work.Right <= work.Left || work.Bottom <= work.Top) return true;
            // The shipped backend uses 1.0. Preserve its DPI policy instead of introducing a second scaling owner.
            values.Add(((info.Flags & 1) != 0, new ImGuiPlatformMonitor(
                new Vector2(rect.Left, rect.Top), new Vector2(rect.Right - rect.Left, rect.Bottom - rect.Top),
                new Vector2(work.Left, work.Top), new Vector2(work.Right - work.Left, work.Bottom - work.Top), 1f)));
            return true;
        };
        if (!EnumDisplayMonitors(0, 0, callback, 0) || values.Count is 0 or > 32) return [];
        GC.KeepAlive(callback);
        return values.OrderByDescending(x => x.Primary).Select(x => x.Monitor).ToList();
    }

    public static bool Refresh()
    {
        var values = Read();
        if (values.Count == 0) return false;
        var platform = ImGui.GetPlatformIO();
        ref var monitors = ref platform.Monitors;
        var same = monitors.Size == values.Count;
        for (var i = 0; same && i < values.Count; i++)
            same = monitors[i].MainPos == values[i].MainPos && monitors[i].MainSize == values[i].MainSize
                && monitors[i].WorkPos == values[i].WorkPos && monitors[i].WorkSize == values[i].WorkSize;
        if (same) return false;
        // Keep ownership of the platform vector: never resize a copied ImVector header.
        monitors.EnsureCapacity(values.Count);
        monitors.Resize(values.Count);
        for (var i = 0; i < values.Count; i++) monitors[i] = values[i];
        return true;
    }

    public static List<ScreenRect> WorkAreas()
    {
        var result = new List<ScreenRect>();
        var monitors = ImGui.GetPlatformIO().Monitors;
        for (var i = 0; i < monitors.Size; i++)
        {
            var monitor = monitors[i];
            if (monitor.WorkSize.X > 0 && monitor.WorkSize.Y > 0)
                result.Add(new ScreenRect(monitor.WorkPos.X, monitor.WorkPos.Y, monitor.WorkSize.X, monitor.WorkSize.Y));
        }
        return result;
    }

    public static ScreenRect WindowArea(ScreenRect reference, bool fullscreen)
    {
        var monitors = ImGui.GetPlatformIO().Monitors;
        var mainAreas = new List<ScreenRect>();
        var workAreas = new List<ScreenRect>();
        for (var i = 0; i < monitors.Size; i++)
        {
            var monitor = monitors[i];
            if (monitor.MainSize.X <= 0 || monitor.MainSize.Y <= 0) continue;
            var main = new ScreenRect(monitor.MainPos.X, monitor.MainPos.Y, monitor.MainSize.X, monitor.MainSize.Y);
            mainAreas.Add(main);
            workAreas.Add(monitor.WorkSize.X > 0 && monitor.WorkSize.Y > 0
                ? new ScreenRect(monitor.WorkPos.X, monitor.WorkPos.Y, monitor.WorkSize.X, monitor.WorkSize.Y) : main);
        }
        if (mainAreas.Count == 0)
        {
            var viewport = ImGui.GetMainViewport();
            return fullscreen ? new ScreenRect(viewport.Pos.X, viewport.Pos.Y, viewport.Size.X, viewport.Size.Y)
                : new ScreenRect(viewport.WorkPos.X, viewport.WorkPos.Y, viewport.WorkSize.X, viewport.WorkSize.Y);
        }
        var selected = ScreenGeometry.SelectWorkArea(reference, mainAreas);
        return fullscreen ? selected : workAreas[mainAreas.IndexOf(selected)];
    }
}
