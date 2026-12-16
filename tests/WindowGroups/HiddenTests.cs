using System.Numerics;
using Dalamud.Bindings.ImGui;

internal static unsafe partial class Program
{
    static bool Submitted(ImGuiWindowPtr window)
    {
        var data = ImGui.GetDrawData();
        for (var i = 0; i < data.CmdListsCount; i++)
            if (data.CmdLists[i] == window.DrawList.Handle) return true;
        return false;
    }

    static void TestHiddenWindows()
    {
        var io = ImGui.GetIO();
        io.DeltaTime = 1f / 60;
        io.AddMousePosEvent(950, 800);
        Run("Initialize");
        const string title = "Test###Managed";
        const string unrelated = "Test###Unmanaged";
        var draws = 0;
        var forcePosition = false;
        var showLate = false;
        var meterTip = false;
        var childTip = false;
        var unrelatedTip = false;
        var hoverCount = 0;
        var clicks = 0;
        var childClicks = 0;
        var held = 0;
        var releases = 0;
        var normalClicks = 0;
        var otherClicks = 0;
        var filter = mgr.GetType().GetMethod("FilterMemberMouse", B)!.CreateDelegate<Func<byte, byte>>(mgr);
        bool Mouse(bool original) => filter(original ? (byte)1 : (byte)0) != 0;
        Vector2 buttonCenter = default;
        var lateBlocked = false;
        ImGuiWindowPtr TipFor(ImGuiWindowPtr owner)
        {
            var windows = ImGui.GetCurrentContext().Windows;
            for (var i = 0; i < windows.Size; i++)
            {
                var w = windows[i];
                if (w.Active && w.LastFrameActive == ImGui.GetFrameCount() && (w.Flags & ImGuiWindowFlags.Tooltip) != 0 &&
                    w.Handle->ParentWindowInBeginStack == owner.Handle)
                    return w;
            }
            throw new Exception("Missing tooltip from owner " + owner.ID);
        }
        const string lateName = "Multibox settings###AI";
        ImGuiWindowPtr child = default;
        void DrawFrame(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                ImGui.NewFrame();
                ImGui.TextUnformatted("implicit debug output");
                if (forcePosition) ImGui.SetNextWindowPos(Vector2.Zero, ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(480, 360), ImGuiCond.FirstUseEver);
                if (ImGui.Begin(title))
                {
                    draws++;
                    ImGui.TextUnformatted("managed");
                    // Like the ACT meter, test the cell rectangle directly, even when NoInputs is set.
                    var row = ImGui.GetWindowPos() + new Vector2(30, 42);
                    var inCell = ImGui.IsMouseHoveringRect(row, row + new Vector2(120, 28));
                    if (Mouse(inCell) && Mouse(ImGui.IsMouseClicked(ImGuiMouseButton.Left))) clicks++;
                    if (inCell && Mouse(ImGui.IsMouseDown(ImGuiMouseButton.Left))) held++;
                    if (inCell && Mouse(ImGui.IsMouseReleased(ImGuiMouseButton.Left))) releases++;
                    if (meterTip && inCell)
                    {
                        hoverCount++;
                        ImGui.SetTooltip("Highest hit");
                    }
                    ImGui.BeginChild("sub", new Vector2(170, 120), true);
                    child = ImGuiP.GetCurrentWindow();
                    ImGui.TextUnformatted("child");
                    if (Mouse(ImGui.IsMouseHoveringRect(row, row + new Vector2(120, 28), false)) &&
                        Mouse(ImGui.IsMouseClicked(ImGuiMouseButton.Left))) childClicks++;
                    if (childTip)
                    {
                        ImGuiP.BeginTooltipEx((ImGuiTooltipFlags)1, ImGuiWindowFlags.None);
                        ImGui.TextUnformatted("Child cell");
                        ImGui.EndTooltip();
                    }
                    ImGui.EndChild();
                    if (ImGui.Button("Test button", new Vector2(120, 25))) normalClicks++;
                    buttonCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * .5f;
                }
                ImGui.End();
                ImGui.SetNextWindowPos(new Vector2(750, 420), ImGuiCond.Always);
                ImGui.Begin(unrelated);
                ImGui.TextUnformatted("unmanaged");
                if (Mouse(ImGui.IsMouseClicked(ImGuiMouseButton.Left))) otherClicks++;
                if (unrelatedTip) ImGui.SetTooltip("Unrelated tooltip");
                ImGui.End();
                if (showLate)
                {
                    ImGui.SetNextWindowPos(new Vector2(-461, -341), ImGuiCond.Always);
                    ImGui.SetNextWindowSize(new Vector2(480, 360), ImGuiCond.FirstUseEver);
                    ImGui.Begin(lateName);
                    if (ImGui.IsWindowAppearing()) lateBlocked = !Mouse(true);
                    ImGui.TextUnformatted("delayed member");
                    ImGui.End();
                }
                ImGui.Render();
                if (Read(mgr, "Error") is string message) throw new Exception(message);
            }
        }
        void ClickRow(bool visible, string tag)
        {
            clicks = childClicks = held = releases = otherClicks = 0;
            io.AddMouseButtonEvent(0, true);
            DrawFrame(2);
            io.AddMouseButtonEvent(0, false);
            DrawFrame(2);
            Check(clicks == (visible ? 1 : 0) && childClicks == clicks && releases == clicks &&
                (held > 0) == visible, $"{tag} rectangle, child, hold, release: {clicks}/{childClicks}/{held}/{releases}");
            Check(otherClicks == 1, tag + " unrelated input remains available");
        }
        void PointAtButton()
        {
            io.AddMousePosEvent(buttonCenter.X, buttonCenter.Y);
            DrawFrame(3);
        }
        void ClickButton()
        {
            normalClicks = 0;
            io.AddMouseButtonEvent(0, true); DrawFrame(2);
            io.AddMouseButtonEvent(0, false); DrawFrame(2);
        }
        DrawFrame(4);
        var window = ImGuiP.FindWindowByName(title);
        var other = ImGuiP.FindWindowByName(unrelated);
        var debug = ImGuiP.FindWindowByName("Debug##Default");
        Run("Import", window.ID, null);
        DrawFrame(5);
        var g = Groups[0]!;
        Check(Submitted(window) && Submitted(other), "open members and unrelated windows are submitted for drawing");
        Run("SetStartupHold", true);
        DrawFrame(3);
        Check(!Submitted(window) && Submitted(other), "startup wait hides only managed windows");
        Run("BeginStartupLayout", (object)Array.CreateInstance(T("ManagedMember"), 0));
        DrawFrame(3);
        Check(Submitted(window), "end of startup wait restores the selected window");
        PointAtButton(); ClickButton();
        Check(normalClicks == 1, "normal button click before collapse");
        io.AddMouseButtonEvent(0, true); DrawFrame();
        Run("Minimize", g);
        io.AddMouseButtonEvent(0, false); DrawFrame();
        Check(normalClicks == 1, "collapse cancels press before release");
        DrawFrame(6);
        Console.WriteLine($"Collapsed member pos={window.Pos} size={window.Size} end={window.Pos + window.Size} hidden={window.Hidden} submitted={Submitted(window)}");
        Check(window.Hidden && !Submitted(window), "collapsed member cannot draw a resize grip at the screen origin");
        Check(!Submitted(debug), "implicit Debug window produces no draw commands");
        var before = draws;
        forcePosition = true;
        DrawFrame(8);
        Check(draws == before + 8 && window.Active && window.LastFrameActive == ImGui.GetFrameCount(),
            "hidden member keeps running its draw callback");
        Check(!Submitted(window) && !Submitted(child) && child.Hidden && Submitted(other),
            "late owner positioning cannot expose the member or child, same-title sibling stays visible");
        void HoverRow()
        {
            io.AddMousePosEvent(window.Pos.X + 80, window.Pos.Y + 52);
            meterTip = true;
            var old = hoverCount;
            DrawFrame(4);
            Check(hoverCount > old, "coordinate-only meter hover still runs");
        }
        HoverRow();
        Check(!Submitted(TipFor(window)), "collapsed meter cannot leave an independent tooltip");
        ClickRow(false, "folded");
        PointAtButton(); ClickButton();
        Check(normalClicks == 0, "no normal clicks through the folded window");
        meterTip = false;
        childTip = true;
        DrawFrame(3);
        Check(!Submitted(TipFor(child)), "hidden child tooltip does not leak");
        unrelatedTip = true;
        DrawFrame(3);
        Check(Submitted(TipFor(other)), "unrelated tooltip is still submitted");
        childTip = unrelatedTip = false;
        io.AddMousePosEvent(12, 8);
        DrawFrame(3);
        var hovered = ImGui.GetCurrentContext().HoveredWindow;
        Check(hovered.Handle != window.Handle && hovered.Handle != child.Handle && hovered.Handle != debug.Handle,
            "hidden widgets do not intercept mouse input");
        var lateMember = Activator.CreateInstance(T("ManagedMember"))!;
        Write(lateMember, "NativeName", "Earlier title###AI");
        Write(lateMember, "RestoreOnStartup", false);
        Members(g).Add(lateMember);
        showLate = true;
        DrawFrame();
        var late = ImGuiP.FindWindowByName(lateName);
        Check(lateBlocked, "first draw of a new member with renamed ### label blocks direct input");
        Check(late.Hidden && !Submitted(late), "newly created member with a changed title is hidden from its first frame");
        DrawFrame(3);
        Check(late.Pos + late.Size == new Vector2(19) && !Submitted(late) && !Submitted(window),
            "overlapping members stay hidden even at previously saved 19-by-19 position");
        io.AddMousePosEvent(16, 16); DrawFrame(3);
        io.AddMouseButtonEvent(0, true); DrawFrame(3);
        io.AddMousePosEvent(241, 161); DrawFrame(4);
        io.AddMouseButtonEvent(0, false); DrawFrame(3);
        Check(late.Size == new Vector2(480, 360) && late.Hidden, "dragging across the old grip cannot resize a hidden member");
        forcePosition = false;
        Run("RevealWindow", title);
        DrawFrame(5);
        Check(Submitted(window) && Submitted(child) && !Submitted(late) && (window.Flags & ImGuiWindowFlags.NoInputs) == 0,
            "showing member restores input and child contents while inactive tab stays hidden");
        HoverRow();
        Check(Submitted(TipFor(window)), "revealed meter immediately shows highest hit again");
        ClickRow(true, "revealed");
        Run("SetHidden", true); DrawFrame(2);
        ClickRow(false, "hide all");
        Run("SetHidden", false); DrawFrame(3);
        HoverRow();
        Write(g, "SelectedMemberId", late.ID);
        DrawFrame(3);
        Check(!Submitted(window) && Submitted(late), "switching tabs reveals only the requested member");
        Check(!Submitted(TipFor(window)), "inactive tab does not leak meter tooltip");
        ClickRow(false, "inactive tab");
        meterTip = false;
        Write(config, "HideToCorner", true);
        Write(g, "SelectedMemberId", window.ID);
        Run("SetWindowMode", g, Mode("Maximized")); DrawFrame(3);
        Run("Minimize", g); DrawFrame(3);
        Check(Submitted(Expand(g)) && !Submitted(window) && !Submitted(late) && Submitted(other),
            "corner mode submits the expand icon without any member grips");
        HoverRow();
        Check(!Submitted(TipFor(window)), "minimized corner group hides selected meter tooltip");
        ClickRow(false, "corner");
        meterTip = false;
        Run("Release", g);
        DrawFrame(3);
        Check(Submitted(window) && Submitted(late), "unmanaging restores rendering for every former member");
        HoverRow();
        ClickRow(true, "unmanaged");
    }
}
