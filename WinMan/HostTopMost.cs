using System.Runtime.InteropServices;

namespace LocalToolkit.WinMan;

/// <summary>
/// 让组合主菜单（Host 窗口）在「游戏窗口是前台」时处于 Windows 最上层，游戏失焦时恢复普通层级。
///
/// 背景：窗口独立模式下每个窗口都是独立的平台窗口，Windows 只提升获得焦点的那个。
/// 副屏上后打开的最大化窗口层级更高，会把主菜单压住；成员窗口（子窗口）不会被压住，
/// 因为它是后来才创建的窗口。ImGui 的「获得焦点就置前」只在 ImGui 内部生效，管不到这个。
///
/// 每帧只读一次窗口的扩展样式判断当前层级，和期望不一致时才调用一次 SetWindowPos，
/// 所以不会每帧强推，也不会和 ImGui 的窗口管理来回抢。
/// </summary>
internal sealed class HostTopMost
{
    private const nint HwndTopMost = -1;
    private const nint HwndNoTopMost = -2;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const int GwlExStyle = -20;
    private const nint WsExTopMost = 0x00000008;

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>前台窗口是否属于本进程（即游戏自己，包括游戏里的插件窗口）。</summary>
    public static bool GameForeground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0) return false;
        GetWindowThreadProcessId(hwnd, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// 把某个窗口的层级调整到与 topMost 一致。已经一致时什么都不做。
    /// 返回 true 表示这次真的调用了系统接口。
    /// </summary>
    public bool Apply(nint hwnd, bool topMost)
    {
        if (hwnd == 0) return false;
        var isTopMost = (GetWindowLongPtr(hwnd, GwlExStyle) & WsExTopMost) != 0;
        if (isTopMost == topMost) return false;
        return SetWindowPos(hwnd, topMost ? HwndTopMost : HwndNoTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }
}
