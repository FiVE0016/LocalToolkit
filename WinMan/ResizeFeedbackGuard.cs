using Dalamud.Bindings.ImGui;

namespace LocalToolkit.WinMan;

internal sealed unsafe class ResizeFeedbackGuard
{
    private uint lastWindow;
    private int releaseFrames;
    public int SuppressedRequests { get; private set; }

    public void Process(ImGuiContextPtr context, bool enabled)
    {
        if (!enabled) { releaseFrames = 0; return; }
        var window = context.ActiveIdWindow;
        var activeResize = false;
        if (window.Handle != null && context.ActiveId != 0)
        {
            for (var i = 0; i < 4 && !activeResize; i++)
                activeResize = context.ActiveId == ImGuiP.GetWindowResizeCornerID(window, i)
                    || context.ActiveId == ImGuiP.GetWindowResizeBorderID(window, (ImGuiDir)i);
        }
        if (activeResize)
        {
            lastWindow = window.ID; releaseFrames = 2;
            SuppressEcho(window);
        }
        else if (releaseFrames > 0)
        {
            releaseFrames--;
            SuppressEcho(ImGuiP.FindWindowByID(lastWindow));
        }
    }

    private void SuppressEcho(ImGuiWindowPtr window)
    {
        if (window.Handle == null || !window.ViewportOwned || window.Viewport.Handle == null) return;
        ImGuiViewportPtr viewport = &window.Viewport.Handle->ImGuiViewport;
        if (viewport.ID == ImGui.GetMainViewport().ID || (viewport.Flags & ImGuiViewportFlags.Minimized) != 0) return;
        // During an ImGui resize its own geometry is authoritative. Late WM_SIZE/WM_MOVE
        // notifications can otherwise replace it with last frame's platform geometry in Begin().
        // Leave genuine OS resize/move events alone outside this specific active-ID interval.
        if (viewport.PlatformRequestResize || viewport.PlatformRequestMove)
        {
            viewport.PlatformRequestResize = false;
            viewport.PlatformRequestMove = false;
            SuppressedRequests++;
        }
    }
}
