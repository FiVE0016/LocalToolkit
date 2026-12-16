using Dalamud.Bindings.ImGui;

namespace LocalToolkit.WinMan;

internal sealed unsafe partial class DockManager
{
    // Set up before plugins draw. EndFramePre is too late for a button which acts on its own
    // coordinate test. Keep drawing the underlying window so its owner can update normally.
    private readonly HashSet<uint> hiddenInputIds = [];
    private int inputFrame = -1;

    private void PrepareMemberInput(ImGuiContext* context)
    {
        hiddenInputIds.Clear();
        foreach (var group in config.Groups)
        foreach (var member in group.Members)
        {
            if (!hidden && presentedMembers.Contains(member) || string.IsNullOrEmpty(member.NativeName)) continue;
            // The name hash also covers a newly-created window before we know its runtime ID.
            hiddenInputIds.Add(ImGuiP.ImHashStr(member.NativeName));
        }
        inputFrame = context->FrameCount;
        if (hiddenInputIds.Count == 0) return;

        // NewFrame has already resolved hovered/active windows using last frame's layout.
        if (InsideHiddenMember(context->HoveredWindow)) context->HoveredWindow = null;
        if (InsideHiddenMember(context->HoveredWindowUnderMovingWindow)) context->HoveredWindowUnderMovingWindow = null;
        if (context->ActiveId != 0 && InsideHiddenMember(context->ActiveIdWindow)) ImGuiP.ClearActiveID();
    }

    private bool InsideHiddenMember(ImGuiWindow* window)
    {
        while (window != null)
        {
            if ((window->Flags & (ImGuiWindowFlags.Popup | ImGuiWindowFlags.Modal | ImGuiWindowFlags.Tooltip)) != 0)
                return false;
            if (hiddenInputIds.Contains(window->ID)) return true;
            if ((window->Flags & ImGuiWindowFlags.ChildWindow) == 0) return false;
            window = window->ParentWindow;
        }
        return false;
    }

    // Only a positive query from this frame and context can be suppressed. Do not change
    // the shared mouse position/buttons or consume an event intended for a visible window.
    private byte FilterMemberMouse(byte result)
    {
        if (result == 0 || disposed || hiddenInputIds.Count == 0 || Error != null) return result;
        var context = ImGui.GetCurrentContext().Handle;
        return (nint)context == contextAddress && context != null && inputFrame == context->FrameCount &&
            InsideHiddenMember(context->CurrentWindow) ? (byte)0 : result;
    }
}
