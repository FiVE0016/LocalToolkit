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
                    ImGui.BeginChild("sub", new Vector2(170, 120), true);
                    child = ImGuiP.GetCurrentWindow();
                    ImGui.TextUnformatted("child");
                    ImGui.EndChild();
                }
                ImGui.End();
                ImGui.SetNextWindowPos(new Vector2(750, 420), ImGuiCond.Always);
                ImGui.Begin(unrelated);
                ImGui.TextUnformatted("unmanaged");
                ImGui.End();
                if (showLate)
                {
                    ImGui.SetNextWindowPos(new Vector2(-461, -341), ImGuiCond.Always);
                    ImGui.SetNextWindowSize(new Vector2(480, 360), ImGuiCond.FirstUseEver);
                    ImGui.Begin(lateName);
                    ImGui.TextUnformatted("delayed member");
                    ImGui.End();
                }
                ImGui.Render();
                if (Read(mgr, "Error") is string message) throw new Exception(message);
            }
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
        Run("Minimize", g);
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
        Write(g, "SelectedMemberId", late.ID);
        DrawFrame(3);
        Check(!Submitted(window) && Submitted(late), "switching tabs reveals only the requested member");
        Write(config, "HideToCorner", true);
        Run("SetWindowMode", g, Mode("Maximized")); DrawFrame(3);
        Run("Minimize", g); DrawFrame(3);
        Check(Submitted(Expand(g)) && !Submitted(window) && !Submitted(late) && Submitted(other),
            "corner mode submits the expand icon without any member grips");
        Run("Release", g);
        DrawFrame(3);
        Check(Submitted(window) && Submitted(late), "unmanaging restores rendering for every former member");
    }
}
