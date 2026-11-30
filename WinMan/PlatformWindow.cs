using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit.WinMan;

/// <summary>
/// 真正把成员窗口的「系统窗口」藏起来，而不只是把它挪到屏幕外。
///
/// 为什么需要：
/// 隐藏成员窗口一直是「挪到很远处 + 把 ImGui 的 Hidden 标上」，但 ImGui 会把推到极远处的
/// 窗口归位到离屏幕最近的合法位置，结果每一个被隐藏的窗口右下角都恰好留在屏幕左上角
/// (19,19) 附近，露出一小块灰块。又因为那是一个独立的系统窗口，Windows 允许拉动它的大小，
/// 用户一拉就把它整个拖了出来（实测：Dalamud 设置、Boss Mod 设置等窗口位置都是
/// 「右下角 = (19,19)」）。
///
/// 这里的做法是直接对平台窗口调用 ShowWindow：藏起来时整个窗口不在桌面上，
/// 既不会露一角，也拉不动。只对「确实有自己的系统窗口」的窗口有效（多视口模式）；
/// 没有独立系统窗口时什么也不做，交给调用方原来的办法。
/// </summary>
internal static unsafe class PlatformWindow
{
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    /// <summary>取窗口自己的系统窗口句柄。没有独立平台窗口时返回 0。</summary>
    public static nint HandleOf(ImGuiWindowPtr window)
    {
        if (!window.ViewportOwned) return 0;
        var viewport = window.Viewport;
        if (viewport.Handle == null) return 0;
        return (nint)viewport.Handle->ImGuiViewport.PlatformHandle;
    }

    /// <summary>
    /// 把系统窗口显示或隐藏。状态已经一致时立即返回，不重复调系统接口。
    /// 用 SW_SHOWNOACTIVATE 恢复，避免把焦点从游戏那里抢走。
    /// </summary>
    public static void SetVisible(ImGuiWindowPtr window, bool visible)
    {
        var hwnd = HandleOf(window);
        if (hwnd == 0) return;
        if (IsWindowVisible(hwnd) == visible) return;
        ShowWindow(hwnd, visible ? SwShowNoActivate : SwHide);
    }
}
