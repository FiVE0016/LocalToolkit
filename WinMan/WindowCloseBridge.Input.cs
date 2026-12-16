using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;

namespace LocalToolkit.WinMan;

// Some embedded windows use the cimgui mouse queries directly instead of ImGui buttons.
// Keep these separate from the title-bar close request so either feature can fail independently.
internal sealed unsafe partial class WindowCloseBridge
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte HoverRect(Vector2 min, Vector2 max, byte clip);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ClickButton(ImGuiMouseButton button, byte repeat);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte QueryButton(ImGuiMouseButton button);

    private Hook<HoverRect>? hover;
    private Hook<ClickButton>? click;
    private Hook<QueryButton>? down, release, doubleClick;
    private volatile bool mouseReady;

    private void InitializeMouse(nint library)
    {
        try
        {
            hover = interop.HookFromAddress<HoverRect>(NativeLibrary.GetExport(library, "igIsMouseHoveringRect"), OnHover);
            click = interop.HookFromAddress<ClickButton>(NativeLibrary.GetExport(library, "igIsMouseClicked"), OnClick);
            down = interop.HookFromAddress<QueryButton>(NativeLibrary.GetExport(library, "igIsMouseDown"), OnDown);
            release = interop.HookFromAddress<QueryButton>(NativeLibrary.GetExport(library, "igIsMouseReleased"), OnRelease);
            doubleClick = interop.HookFromAddress<QueryButton>(NativeLibrary.GetExport(library, "igIsMouseDoubleClicked"), OnDoubleClick);
            hover.Enable();
            click.Enable();
            down.Enable();
            release.Enable();
            doubleClick.Enable();
            mouseReady = true;
            log.Information("[窗口管理] 已接入隐藏成员的鼠标保护。");
        }
        catch (Exception error)
        {
            DisposeMouse();
            log.Warning("[窗口管理] 隐藏成员的自定义鼠标检测保护未加载。{Error}", DiagnosticPrivacy.Error(error));
        }
    }

    private byte Filter(byte result) =>
        result == 0 || !mouseReady || disposed || renderThread != Environment.CurrentManagedThreadId
            ? result : filterMouse(result);

    private byte OnHover(Vector2 min, Vector2 max, byte clip) =>
        Filter(hover!.OriginalDisposeSafe(min, max, clip));
    private byte OnClick(ImGuiMouseButton button, byte repeat) =>
        Filter(click!.OriginalDisposeSafe(button, repeat));
    private byte OnDown(ImGuiMouseButton button) => Filter(down!.OriginalDisposeSafe(button));
    private byte OnRelease(ImGuiMouseButton button) => Filter(release!.OriginalDisposeSafe(button));
    private byte OnDoubleClick(ImGuiMouseButton button) => Filter(doubleClick!.OriginalDisposeSafe(button));

    private void DisposeMouse()
    {
        mouseReady = false;
        doubleClick?.Dispose();
        release?.Dispose();
        down?.Dispose();
        click?.Dispose();
        hover?.Dispose();
    }
}
