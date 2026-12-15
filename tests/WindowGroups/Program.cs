using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Collections;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

internal static unsafe class Program
{
    const BindingFlags B = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly kit = null!;
    static object mgr = null!, config = null!;
    static int saves, passes;
    static bool openA = true, openB = true, openC = true;
    static Type T(string name) => kit.GetType("LocalToolkit.WinMan." + name, true)!;
    static object? Read(object target, string name) => target.GetType().GetProperty(name, B)?.GetValue(target) ?? target.GetType().GetField(name, B)?.GetValue(target);
    static void Write(object target, string name, object value) => target.GetType().GetProperty(name, B)!.SetValue(target, value);
    static object? Run(string method, params object?[] parameters) => mgr.GetType().GetMethod(method, B)!.Invoke(mgr, parameters);
    static IList Groups => (IList)Read(config, "Groups")!;
    static IList Members(object group) => (IList)Read(group, "Members")!;
    static uint Id(string name) => ImGuiP.FindWindowByName(name).ID;
    static void Check(bool yes, string label)
    {
        if (!yes) throw new Exception("FAIL " + label);
        Console.WriteLine($"PASS {++passes}: {label}");
    }
    static void DrawMember(string name, ref bool open, Vector2 pos)
    {
        if (!open) return;
        ImGui.SetNextWindowPos(pos, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new(480, 360), ImGuiCond.FirstUseEver);
        if (ImGui.Begin(name, ref open)) ImGui.TextUnformatted("Test body");
        ImGui.End();
    }
    static void Frame(int count = 1)
    {
        for (int i = 0; i < count; ++i)
        {
            ImGui.NewFrame();
            DrawMember("Member A", ref openA, new(55, 80));
            DrawMember("Member B", ref openB, new(600, 80));
            DrawMember("Member C", ref openC, new(1150, 80));
            ImGui.EndFrame();
            if (Read(mgr, "Error") is string msg) throw new Exception("Controller error: " + msg);
        }
    }
    static void Click(Vector2 pos)
    {
        var io = ImGui.GetIO();
        io.AddMousePosEvent(pos.X, pos.Y);
        Frame(2);
        io.AddMouseButtonEvent(0, true); Frame();
        io.AddMouseButtonEvent(0, false); Frame(3);
    }
    static void CloseX(ImGuiWindowPtr w)
    {
        var h = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.Y * 2;
        Click(w.Pos + new Vector2(w.Size.X - h / 2, h / 2));
    }
    static ImGuiWindowPtr Dialog() => ImGuiP.FindWindowByName("确认解除组合###LocalToolkit.WinMan.ConfirmGroupClose");
    static bool Prompt(int count)
    {
        var stack = ImGui.GetCurrentContext().OpenPopupStack.Size;
        var pending = Read(mgr, "pendingGroupClose") as Array;
        if (count == 0) return stack == 0 && pending == null;
        var w = Dialog();
        return stack == 1 && pending?.Length == count && w.Handle != null && w.Active;
    }
    static void Button(bool confirm)
    {
        var w = Dialog();
        var style = ImGui.GetStyle();
        var pos = w.Pos + w.WindowPadding;
        var y = w.Pos.Y + w.Size.Y - w.WindowPadding.Y - 0.5f * ImGui.GetFrameHeight();
        var x = pos.X + style.FramePadding.X + 3f;
        if (confirm) x += ImGui.CalcTextSize("取消").X + 2 * style.FramePadding.X + style.ItemSpacing.X;
        Console.WriteLine($"Dialog {w.Pos} {w.Size}, click {x},{y} confirm={confirm}");
        Click(new(x, y));
    }
    static string Snapshot(object group) => string.Join(",", Members(group).Cast<object>().Select(m => $"{Read(m, "WindowId")}/{Read(m, "RestoreOnStartup")}"));
    static object MakeAB()
    {
        openB = true;
        Frame(3);
        Run("Import", Id("Member A"), null);
        Frame(3);
        var group = Groups[Groups.Count - 1]!;
        Run("Import", Id("Member B"), group);
        Frame(5);
        openB = false;
        Frame(12);
        Check(Members(group).Count == 2 && (bool)Read(Members(group)[0]!, "RestoreOnStartup")! && !(bool)Read(Members(group)[1]!, "RestoreOnStartup")!, "mixed open and closed members tracked");
        return group;
    }
    static object Mode(string value) => Enum.Parse(T("GroupWindowMode"), value);
    static object Corner(string value) => Enum.Parse(T("ExpandButtonCorner"), value);
    static ImGuiWindowPtr Expand(object g) => ImGuiP.FindWindowByName("###LocalToolkit.WinMan.Expand." + Read(g, "Id"));
    static bool Active(ImGuiWindowPtr w) => w.Handle != null && w.Active;
    static void TestCorner(object g)
    {
        var host = ImGuiP.FindWindowByName((string)Read(g, "NativeName")!);
        var previous = Read(g, "Bounds");
        var selection = Read(g, "SelectedMemberId");
        var state = Snapshot(g);
        Run("SetWindowMode", g, Mode("Maximized")); Frame(3);
        Run("Minimize", g); Frame(3);
        Check(Active(host) && host.Collapsed && Equals(Read(g, "WindowMode"), Mode("Normal")) && !Active(Expand(g)), "legacy minimize returns to normal title bar");
        Write(config, "HideToCorner", true);
        Frame(2);
        Check(Active(host) && host.Collapsed && !Active(Expand(g)), "normal mode keeps its title bar");
        Run("RevealWindow", "Member A"); Frame(3);
        var placement = T("DockManager").GetMethod("CornerPosition", BindingFlags.Static | BindingFlags.NonPublic)!;
        var area = Activator.CreateInstance(T("Core.ScreenRect"), [-2560f, -420f, 2560f, 1400f])!;
        foreach (var name in new[] { "TopLeft", "BottomLeft", "TopRight", "BottomRight" })
        {
            var expected = new Vector2(name.EndsWith("Left") ? -2554 : -38, name.StartsWith("Bottom") ? 942 : -414);
            Check((Vector2)placement.Invoke(null, [area, Corner(name), 32f, 0])! == expected, "negative-coordinate work area " + name);
        }
        foreach (var mode in new[] { "Maximized", "Fullscreen" })
        {
            Run("SetWindowMode", g, Mode(mode)); Frame(4);
            var beforeHide = Read(g, "Bounds");
            foreach (var name in new[] { "TopLeft", "BottomLeft", "TopRight", "BottomRight" })
            {
                Write(config, "ExpandCorner", Corner(name));
                Run("Minimize", g); Frame(10);
                var icon = Expand(g);
                var tag = mode + " / " + name;
                Check(Active(icon) && !Active(host) && icon.Size.X == icon.Size.Y && icon.Size.X >= 28 && icon.Size.X <= 48 &&
                     (icon.Flags & ImGuiWindowFlags.NoTitleBar) != 0, tag + " full-width host removed");
                var pos = icon.Pos;
                var v = ImGui.GetMainViewport();
                var expected = v.WorkPos + new Vector2(name.EndsWith("Left") ? 6 : v.WorkSize.X - icon.Size.X - 6, name.StartsWith("Bottom") ? v.WorkSize.Y - icon.Size.Y - 6 : 6);
                Check(Vector2.Distance(pos, expected) < 1.5f, tag + " button at " + pos);
                Check(Equals(Read(g, "Bounds"), beforeHide) && Equals(Read(g, "WindowMode"), Mode(mode)) && Equals(Read(g, "RestoreBounds"), previous) &&
                    Equals(Read(g, "SelectedMemberId"), selection) && Snapshot(g) == state, tag + " saved geometry and member states");
                ImGui.GetIO().AddMousePosEvent(900, 8); Frame(2);
                var hovered = ImGui.GetCurrentContext().HoveredWindow;
                Check(hovered.Handle == null || (hovered.ID != host.ID && hovered.ID != icon.ID), tag + " no click interception at center top");
                Run("SetHidden", true); Frame(3);
                Check(!Active(icon) && !Active(host), tag + " global hide removes corner button");
                Run("SetHidden", false); Frame(4);
                Click(icon.Pos + icon.Size * 0.5f);
                Check(!Active(icon) && Active(host) && !host.Collapsed && Equals(Read(g, "Bounds"), beforeHide) &&
                    Equals(Read(g, "WindowMode"), Mode(mode)) && Snapshot(g) == state, tag + " click expands original layout");
            }
            Write(g, "PendingCollapse", true); Frame(4);
            Check(Active(Expand(g)), mode + " settings collapse");
            Write(g, "PendingCollapse", false); Frame(4);
            Check(Active(host) && !host.Collapsed, mode + " settings expand");
        }
        Run("Import", Id("Member C"), null); Frame(4);
        var second = Groups[1]!;
        Run("SetWindowMode", second, Mode("Maximized")); Frame(3);
        Run("Minimize", second); Run("Minimize", g); Frame(4);
        Check(Active(Expand(g)) && Active(Expand(second)) && Vector2.Distance(Expand(g).Pos, Expand(second).Pos) > Expand(g).Size.X, "two groups use separate buttons");
        Run("Release", second); Frame(4);
        Run("RevealWindow", "Member A"); Frame(4);
        Check(Active(host) && !host.Collapsed && Groups.Count == 1, "reveal works from corner");
        Run("Minimize", g); Frame(4);
        Write(config, "HideToCorner", false); Frame(4);
        Check(!Active(Expand(g)) && Active(host) && !host.Collapsed, "turning off corner mode restores toolbar");
        Run("SetWindowMode", g, Mode("Normal")); Frame(5);
        Check(Equals(Read(g, "Bounds"), previous) && Equals(Read(g, "SelectedMemberId"), selection) && Snapshot(g) == state, "return to initial group preserves original bounds and member selection");
    }
    static void TestSavedLayout()
    {
        // Reload a synthetic ultrawide layout without opening or changing any user files.
        var io = ImGui.GetIO();
        var screen = io.DisplaySize;
        ref var monitors = ref ImGui.GetPlatformIO().Monitors;
        var original = monitors[0];
        io.DisplaySize = new(3440, 1440);
        monitors[0] = new ImGuiPlatformMonitor(Vector2.Zero, io.DisplaySize, Vector2.Zero, io.DisplaySize, 1);
        Frame(2);
        var saved = Activator.CreateInstance(T("ManagedGroup"))!;
        Write(saved, "Collapsed", true);
        Write(saved, "WindowMode", Mode("Maximized"));
        Write(saved, "Bounds", Activator.CreateInstance(T("Core.ScreenRect"), [0f, 0f, 3440f, 1440f])!);
        for (int i = 0; i < 16; i++)
        {
            var member = Activator.CreateInstance(T("ManagedMember"))!;
            Write(member, "NativeName", "Closed " + i);
            Write(member, "RestoreOnStartup", false);
            Members(saved).Add(member);
        }
        Write(config, "ConfirmGroupClose", true);
        Write(config, "HideToCorner", true);
        Write(config, "ExpandCorner", Corner("TopRight"));
        Groups.Add(saved);
        var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(config), T("Configuration"))!;
        var g = ((IList)Read(loaded, "Groups")!)[0]!;
        Groups[0] = g;
        Check((bool)Read(loaded, "HideToCorner")! && (bool)Read(loaded, "ConfirmGroupClose")! &&
            Equals(Read(loaded, "ExpandCorner"), Corner("TopRight")), "both switches and corner survive saving");
        Run("SetStartupHold", true);
        Run("BeginStartupLayout", (object)Array.CreateInstance(T("ManagedMember"), 0));
        Frame(10);
        var icon = Expand(g);
        var name = (string)Read(g, "NativeName")!;
        Check(Active(icon) && !Active(ImGuiP.FindWindowByName(name)) && icon.Pos.X + icon.Size.X == 3434 && icon.Pos.Y == 6, "3440x1440 starts collapsed without a full-width host");
        Write(config, "ExpandCorner", Corner("BottomLeft"));
        Frame(3);
        Check(icon.Pos.X == 6 && icon.Pos.Y + icon.Size.Y == 1434, "corner change applies while hidden");
        Run("Release", g); Frame(3);
        Check(Prompt(1), "hidden group can request close confirmation");
        Button(false);
        Check(Prompt(0) && Groups.Count == 1 && Active(icon) && !Active(ImGuiP.FindWindowByName(name)), "cancel keeps corner state");
        Click(icon.Pos + icon.Size * 0.5f);
        var host = ImGuiP.FindWindowByName(name);
        Check(Active(host) && !host.Collapsed && host.Size.X == 3440 && Snapshot(g) == Snapshot(saved), "expand at launch preserves all sixteen closed member states");
        Click(host.Pos + new Vector2(host.WindowPadding.X + 5, host.WindowPadding.Y + ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.Y * 2 + 6));
        Check(Active(icon) && !Active(host), "click toolbar hide button");
        Write(config, "ConfirmGroupClose", false);
        Run("Release", g); Frame(3);
        Check(!Active(icon) && Groups.Count == 0, "remove collapsed group also removes button");
        Write(config, "HideToCorner", false);
        io.DisplaySize = screen;
        monitors[0] = original;
        Frame(2);
    }
    static void Test()
    {
        Run("SetStartupHold", true);
        Check(!(bool)Read(mgr, "StartupHoldActive")!, "empty layout does not park settings off screen");
        Run("Initialize");
        Frame(3);
        Check(!(bool)Read(config, "ConfirmGroupClose")! && !(bool)Read(config, "HideToCorner")!, "both new settings are opt-in");
        TestSavedLayout();
        var g = MakeAB();
        var baseline = Snapshot(g);
        TestCorner(g);
        Write(config, "ConfirmGroupClose", true);
        Run("Import", Id("Member C"), null); Frame(4);
        var two = Groups[1]!;
        var snap2 = Snapshot(two);
        var host = ImGuiP.FindWindowByName((string)Read(g, "NativeName")!);
        int savedBefore = saves;
        CloseX(host);
        Check(Prompt(1) && Groups.Count == 2, "click host X requests one confirmation");
        Run("RestoreAll"); Frame(3);
        Check(Prompt(1) && Groups.Count == 2, "pending prompt cannot widen to all groups");
        Button(false);
        Check(Prompt(0) && Groups.Count == 2 && Snapshot(g) == baseline && Snapshot(two) == snap2, "Cancel keeps groups and original member states");
        Run("Release", g); Frame(3);
        Check(Prompt(1), "settings release also prompts");
        CloseX(Dialog());
        Check(Prompt(0) && Groups.Count == 2 && Snapshot(g) == baseline, "closing the dialog cancels");
        Run("RestoreAll"); Frame(3);
        Check(Prompt(2) && Groups.Count == 2, "RestoreAll presents one confirmation covering both groups");
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, true); Frame();
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, false); Frame(2);
        Check(Prompt(0) && Groups.Count == 2 && Snapshot(g) == baseline, "Escape cancels restore all");
        Run("Release", g); Frame(3);
        Run("SetHidden", true); Frame(2);
        Check(Prompt(0) && Groups.Count == 2, "global hide cancels confirmation");
        Run("SetHidden", false); Frame(3);
        Check(saves == savedBefore, "cancel actions do not persist any layout change");
        Run("Release", g); Frame(3);
        Button(true);
        Check(Prompt(0) && Groups.Count == 1 && Groups[0] == two && saves == savedBefore + 1, "confirm removes only the requested group, once");
        Check(Snapshot(g) == baseline && Snapshot(two) == snap2 && openA && !openB && openC, "group release leaves open/closed members intact");
        g = MakeAB();
        Run("RestoreAll"); Frame(4);
        Check(Prompt(2), "restore all still works after a previous confirmation");
        Button(true);
        Check(Prompt(0) && Groups.Count == 0 && Snapshot(g) == baseline && Snapshot(two) == snap2, "confirm all restores both groups and keeps member states");
        Write(config, "ConfirmGroupClose", false);
        g = MakeAB();
        CloseX(ImGuiP.FindWindowByName((string)Read(g, "NativeName")!));
        Check(Prompt(0) && Groups.Count == 0, "switch off restores immediate close with X");
        g = MakeAB();
        Run("Import", Id("Member C"), null); Frame(3);
        Run("RestoreAll"); Frame(3);
        Check(Prompt(0) && Groups.Count == 0, "switch off restores all immediately");
        g = MakeAB();
        Write(config, "ConfirmGroupClose", true);
        Run("Release", g); Frame(3);
        Check(Prompt(1), "pending prompt active before Dispose");
        Run("Dispose");
        Frame(3);
        Check(ImGui.GetCurrentContext().OpenPopupStack.Size == 0, "no lingering modal after unload");
        Check(Groups.Count == 1 && Snapshot(g) == baseline, "unloading during a pending prompt preserves the group record");
    }
    static int Main(string[] args)
    {
        if (args.Length != 2) throw new ArgumentException("Expected <hooks-directory> <LocalToolkit.dll>");
        var hooks = Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving += (c, n) => File.Exists(Path.Combine(hooks, n.Name + ".dll")) ? c.LoadFromAssemblyPath(Path.Combine(hooks, n.Name + ".dll")) : null;
        var dal = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(hooks, "Dalamud.dll"));
        kit = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
        var context = ImGui.CreateContext();
        Console.WriteLine($"ImGui {ImGui.GetVersion()}, Dalamud {dal.GetName().Version}, toolkit {kit.GetName().Version}, .NET {Environment.Version}");
        try
        {
            var io = ImGui.GetIO(); io.DisplaySize = new(1920, 1080); io.DeltaTime = 1f / 60; io.IniFilename = null;
            io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
            io.Fonts.AddFontDefault(); io.Fonts.Build();
            ref var monitors = ref ImGui.GetPlatformIO().Monitors;
            monitors.EnsureCapacity(1); monitors.Resize(1);
            monitors[0] = new ImGuiPlatformMonitor(Vector2.Zero, io.DisplaySize, Vector2.Zero, new(1920, 1040), 1);
            config = Activator.CreateInstance(T("Configuration"))!;
            Write(config, "RefreshMonitors", false);
            var logger = DispatchProxy.Create(dal.GetType("Dalamud.Plugin.Services.IPluginLog", true)!, typeof(Log));
            var dispatcher = RuntimeHelpers.GetUninitializedObject(T("RenderDispatcher"));
            var ctor = T("DockManager").GetConstructors(B).Single(c => c.GetParameters()[0].ParameterType == config.GetType());
            mgr = ctor.Invoke([config, (Action)(() => saves++), logger, dispatcher, null]);
            Test();
            Console.WriteLine($"Success: {passes} cases. No game process, platform window, or file-backed layout.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { if (mgr != null) Run("Dispose"); ImGui.DestroyContext(context); }
    }
}
public class Log : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name is "Warning" or "Error") Console.WriteLine(method.Name + " " + string.Join(' ', args ?? []));
        return method?.ReturnType.IsValueType == true && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
    }
}
