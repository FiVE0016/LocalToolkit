using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Collections;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    const BindingFlags B = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly kit = null!;
    static object mgr = null!, config = null!;
    static int saves, passes;
    static bool openA = true, openB = true, openC = true;
    const string Settings = "自用工具箱###LocalToolkit.WinMan.Settings";
    static bool openSettings;
    static Type T(string name) => kit.GetType("LocalToolkit.WinMan." + name, true)!;
    static object? Read(object target, string name) => target.GetType().GetProperty(name, B)?.GetValue(target) ?? target.GetType().GetField(name, B)?.GetValue(target);
    static void Write(object target, string name, object value) => target.GetType().GetProperty(name, B)!.SetValue(target, value);
    static object? Run(string method, params object?[] parameters) => mgr.GetType().GetMethod(method, B)!.Invoke(mgr, parameters);
    static IList Groups => (IList)Read(config, "Groups")!;
    static IList Members(object group) => (IList)Read(group, "Members")!;
    static uint Id(string name) => ImGuiP.FindWindowByName(name).ID;
    static void TestAutoSprint()
    {
        var canSprint = kit.GetType("LocalToolkit.PlayerUtilityModule", true)!
            .GetMethod("CanAutoSprint", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<bool, bool, bool, bool, bool>>();
        Check(!canSprint(false, false, false, false), "PvE sprint stays ready while idle");
        Check(!canSprint(true, true, false, false), "PvE sprint is reserved in combat even while moving");
        Check(!canSprint(true, false, true, false), "PvE sprint stays ready while standing in combat");
        Check(canSprint(false, true, true, false), "out-of-combat movement allows sprint with weapon sheathed");
        Check(!canSprint(false, true, true, true), "sheathed-only sprint respects drawn weapon");
        Check(canSprint(false, true, false, true), "drawn weapon allowed when sheathed-only is disabled");
    }

    static void TestCombatOptionDefaults()
    {
        var type = kit.GetType("LocalToolkit.Configuration", true)!;
        var optional = new[] { "MeleePositionals", "MeleePositionalIncludeCleared", "JobGaugesBehindUi", "QuickPanelOnTop",
            "AutoBestGearset", "AutoAoePosition", "CliffGuard", "CliffGuardOutOfCombat", "CliffGuardManual", "CliffGuardDash", "PveAutoAttack" };
        var fresh = Activator.CreateInstance(type)!;
        Check(Read(fresh, "Version") is 18, "fresh configuration remains v18 with PvP action settings");
        var old = JsonConvert.DeserializeObject("""{"Version":17,"ManualTargetPriority":true}""", type)!;
        var upgraded = JsonConvert.DeserializeObject("""{"Version":18,"MeleePositionals":true,"CliffGuard":true,"CliffGuardManual":true,"CliffGuardDash":true}""", type)!;
        Check(new[] { fresh, old, upgraded }.All(c => Read(c, "CliffDashDirections") is IDictionary { Count: 0 }),
            "new and existing configurations start without dash direction overrides");
        var gearConfig = type.GetMethod("Copy", B)!.Invoke(upgraded, null)!;
        var attackConfig = type.GetMethod("Copy", B)!.Invoke(old, null)!;
        Write(attackConfig, "PveAutoAttack", true);
        var savedAttack = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(attackConfig), type)!;
        Check(Read(savedAttack, "PveAutoAttack") is true && Read(savedAttack, "ManualTargetPriority") is true &&
            Read(old, "PveAutoAttack") is false && Read(savedAttack, "PvpStartEnabled") is false,
            "PvE auto-attack is independent of manual targeting and PvP settings");
        Write(gearConfig, "AutoBestGearset", true);
        var savedGearConfig = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(gearConfig), type)!;
        Check(Read(savedGearConfig, "AutoBestGearset") is true && Read(upgraded, "AutoBestGearset") is false &&
            Read(savedGearConfig, "CliffGuard") is true, "gear update opt-in persists and preserves other switches");
        TestDashDirectionSettings(type);
        TestPvpTargetingSettings(type, fresh, old, upgraded);
        Check(new[] { fresh, old, upgraded }.All(c => Read(c, "WrathPvpMonkFix") is false),
            "Wrath PvP Monk fix defaults off for new, v17 and existing v18 configurations");
        foreach (var monk in new[] { false, true })
        foreach (var tank in new[] { false, true })
        {
            var copy = type.GetMethod("Copy", B)!.Invoke(upgraded, null)!;
            Write(copy, "WrathTankMovementTargeting", tank);
            Write(copy, "WrathPvpMonkFix", monk);
            var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(copy), type)!;
            Check(Equals(Read(loaded, "WrathPvpMonkFix"), monk) && Equals(Read(loaded, "WrathTankMovementTargeting"), tank) &&
                Read(loaded, "MeleePositionals") is true && Read(loaded, "AutoAoePosition") is false &&
                Read(loaded, "Version") is 18 && Read(upgraded, "WrathPvpMonkFix") is false,
                $"Wrath PvP Monk fix={monk} and tank targeting={tank} persist independently in v18");
        }
        Check(Read(upgraded, "MeleePositionalSolo") is true && Read(upgraded, "MeleePositionals") is true &&
            Read(upgraded, "CliffGuard") is true && Read(upgraded, "CliffGuardManual") is true &&
            Read(upgraded, "CliffGuardDash") is true && Read(upgraded, "CliffGuardOutOfCombat") is false,
            "retain existing protections and keep out-of-combat option opt-in");
        {
            Check(Read(upgraded, "MeleePositionalIncludeCleared") is false, "manual cancellation remains respected on upgrade");
            var copy = type.GetMethod("Copy", B)!.Invoke(upgraded, null)!;
            Write(copy, "MeleePositionalIncludeCleared", true);
            var restored = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(copy), type)!;
            Check(Read(restored, "MeleePositionalIncludeCleared") is true && Read(restored, "MeleePositionalSolo") is true &&
                Read(upgraded, "MeleePositionalIncludeCleared") is false, "include manually cleared target option saves independently");
        }
        Write(upgraded, "MeleePositionalSolo", false);
        Write(upgraded, "AutoAoePosition", true);
        var areaConfig = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(upgraded), type)!;
        Check(Read(areaConfig, "AutoAoePosition") is true && Read(areaConfig, "MeleePositionals") is true &&
            Read(areaConfig, "QuickPanelOnTop") is false, "auto AoE positioning persists independently");
        Check(Read(JsonConvert.DeserializeObject(JsonConvert.SerializeObject(upgraded), type)!, "MeleePositionalSolo") is false,
            "solo positioning can be disabled independently");
        Check(optional.All(name => Read(fresh, name) is false && Read(old, name) is false),
            "new combat and UI options stay off for fresh and pre-upgrade settings");
        var priorUi = JsonConvert.DeserializeObject("""{"Version":18,"JobGaugesBehindUi":true}""", type)!;
        Check(Read(priorUi, "JobGaugesBehindUi") is true && Read(priorUi, "QuickPanelOnTop") is false,
            "existing gauge setting does not enable quick panel on upgrade");
        foreach (var gaugesBehind in new[] { false, true })
        foreach (var panelOnTop in new[] { false, true })
        {
            var copy = type.GetMethod("Copy", B)!.Invoke(priorUi, null)!;
            Write(copy, "JobGaugesBehindUi", gaugesBehind);
            Write(copy, "QuickPanelOnTop", panelOnTop);
            var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(copy), type)!;
            Check(Equals(Read(loaded, "JobGaugesBehindUi"), gaugesBehind) && Equals(Read(loaded, "QuickPanelOnTop"), panelOnTop) &&
                Read(priorUi, "JobGaugesBehindUi") is true && Read(priorUi, "QuickPanelOnTop") is false,
                $"gauges behind={gaugesBehind} and quick panel on top={panelOnTop} persist independently");
        }
        Check(Read(upgraded, "CliffGuardProbe") is true, "ground check works with legacy cliff settings");
        foreach (var probe in new[] { false, true })
        foreach (var manual in new[] { false, true })
        foreach (var dash in new[] { false, true })
        foreach (var outside in new[] { false, true })
        {
            var copy = type.GetMethod("Copy", B)!.Invoke(old, null)!;
            Write(copy, "CliffGuard", true);
            Write(copy, "CliffGuardOutOfCombat", outside);
            Write(copy, "CliffGuardManual", manual);
            Write(copy, "CliffGuardDash", dash);
            Write(copy, "CliffGuardProbe", probe);
            var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(copy), type)!;
            Check(Equals(Read(loaded, "CliffGuardProbe"), probe) && Read(loaded, "CliffGuard") is true && Equals(Read(loaded, "CliffGuardManual"), manual) &&
                Equals(Read(loaded, "CliffGuardDash"), dash) && Read(loaded, "ManualTargetPriority") is true &&
                Equals(Read(loaded, "CliffGuardOutOfCombat"), outside) && Read(old, "CliffGuard") is false,
                $"manual={manual}, dash={dash}, outside={outside} settings persist independently");
        }
    }

    static void TestPvpTargetingSettings(Type type, params object[] defaults)
    {
        Check(defaults.All(c => Read(c, "PvpTargeting") is false && Read(c, "PvpPreferSelected") is false &&
            Read(c, "PvpFocusFire") is false && Read(c, "PvpPractice") is false),
            "PvP targeting, target preference, focus fire and practice default off on new and old settings");

        // A stale session toggle must never enable the rotation on the next load.
        var source = JsonConvert.DeserializeObject("""
            {"Version":18,"WrathPvpMonkFix":true,"ManualTargetPriority":true,"RotationEnabled":true,"PvpRotation":true}
            """, type)!;
        TestPvpActionSettings(type, source, defaults);
        foreach (var targeting in new[] { false, true })
        foreach (var prefer in new[] { false, true })
        foreach (var focus in new[] { false, true })
        foreach (var practice in new[] { false, true })
        {
            var copy = type.GetMethod("Copy", B)!.Invoke(source, null)!;
            Write(copy, "PvpTargeting", targeting);
            Write(copy, "PvpPreferSelected", prefer);
            Write(copy, "PvpFocusFire", focus);
            Write(copy, "PvpPractice", practice);
            var json = JsonConvert.SerializeObject(copy);
            var saved = Newtonsoft.Json.Linq.JObject.Parse(json);
            var loaded = JsonConvert.DeserializeObject(json, type)!;
            Check(Equals(Read(loaded, "PvpTargeting"), targeting) && Equals(Read(loaded, "PvpPreferSelected"), prefer) &&
                Equals(Read(loaded, "PvpFocusFire"), focus) && Equals(Read(loaded, "PvpPractice"), practice) &&
                Read(loaded, "PvpBurstGuard") is false && Read(loaded, "ManualTargetPriority") is true &&
                Read(loaded, "WrathPvpMonkFix") is true && Read(loaded, "Version") is 18,
                $"PvP targeting={targeting}, prefer selected={prefer}, focus={focus}, practice={practice} persist independently");
            Check(saved["RotationEnabled"] == null && saved["PvpRotation"] == null && saved["PvpAutoRotation"] == null,
                $"PvP rotation remains session-only with targeting={targeting}, prefer selected={prefer}, focus={focus}, practice={practice}");
        }
    }

    static void TestPvpActionSettings(Type type, object source, object[] defaults)
    {
        var options = new (string Name, object Initial, object Changed)[]
        {
            ("PvpWhileSheathed", false, true),
            ("PvpAllSkills", true, false),
            ("PvpMachinistAllAttacks", false, true),
            ("PvpMachinistStableIcon", true, false),
            ("PvpSealRockStableIcon", true, false),
            ("PvpSummonerLimit", true, false),
            ("PvpSummonerComet", true, false),
            ("PvpPaladinLimit", true, false),
            ("PvpWarriorLimit", true, false),
            ("PvpWarriorFrontlinePull", true, false),
            ("PvpAutoRecuperate", true, false),
            ("PvpHealThreshold", 65, 72),
            ("PvpAutoPurify", true, false),
            ("PvpAutoGuard", false, true),
            ("PvpGuardThreshold", 25, 18),
            ("PvpBurstGuard", false, true),
            ("PvpAutoAbilities", true, false),
            ("PvpAutoRole", true, false),
        };
        foreach (var (name, initial, changed) in options)
        {
            Check(defaults.All(c => Equals(Read(c, name), initial)),
                $"{name} defaults to {initial} for fresh, v17 and existing v18 settings");
            var copy = type.GetMethod("Copy", B)!.Invoke(source, null)!;
            Write(copy, name, changed);
            var json = JsonConvert.SerializeObject(copy);
            var loaded = JsonConvert.DeserializeObject(json, type)!;
            Check(options.All(o => Equals(Read(loaded, o.Name), o.Name == name ? changed : o.Initial)) &&
                Equals(Read(source, name), initial) && Read(loaded, "Version") is 18 &&
                Read(loaded, "WrathPvpMonkFix") is true && Read(loaded, "ManualTargetPriority") is true &&
                Read(loaded, "PvpTargeting") is false && Read(loaded, "PvpPreferSelected") is false &&
                Read(loaded, "PvpFocusFire") is false && Read(loaded, "PvpPractice") is false,
                $"{name} persists independently without modifying other v18 settings");
            var saved = Newtonsoft.Json.Linq.JObject.Parse(json);
            Check(saved["RotationEnabled"] == null && saved["PvpRotation"] == null && saved["PvpAutoRotation"] == null,
                $"saving {name} never persists the session rotation toggle");
        }
    }

    static void TestDashDirectionSettings(Type type)
    {
        var direction = kit.GetType("LocalToolkit.DashDirection", true)!;
        object Mode(string name) => Enum.Parse(direction, name);
        static IDictionary Directions(object settings) => (IDictionary)Read(settings, "CliffDashDirections")!;

        var source = JsonConvert.DeserializeObject("""
            {"Version":18,"CliffGuard":true,"CliffGuardDash":true,"CliffDashDirections":{"94":3,"24402":2,"16010":4}}
            """, type)!;
        var original = Directions(source);
        Check(Equals(original[94u], Mode("CameraForward")) && Equals(original[24402u], Mode("CharacterBackward")) &&
            Equals(original[16010u], Mode("CameraBackward")), "load distinct numeric direction settings by action ID");

        var copy = type.GetMethod("Copy", B)!.Invoke(source, null)!;
        var edited = Directions(copy);
        Check(!ReferenceEquals(original, edited) && edited.Count == 3 && Equals(edited[94u], original[94u]) &&
            Equals(edited[24402u], original[24402u]) && Equals(edited[16010u], original[16010u]),
            "copy dash directions into a separate dictionary");
        edited[94u] = Mode("CharacterForward");
        edited.Remove(24402u);
        Check(original.Count == 3 && Equals(original[94u], Mode("CameraForward")) &&
            Equals(original[24402u], Mode("CharacterBackward")) && Equals(edited[16010u], Mode("CameraBackward")),
            "changing or resetting one skill leaves the original settings and other skills intact");

        var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(copy), type)!;
        var restored = Directions(loaded);
        Check(restored.Count == 2 && Equals(restored[94u], Mode("CharacterForward")) && !restored.Contains(24402u) &&
            Equals(restored[16010u], Mode("CameraBackward")) && Read(loaded, "CliffGuard") is true &&
            Read(loaded, "CliffGuardDash") is true, "saved directions and per-skill resets survive reload");
    }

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
            DrawMember(Settings, ref openSettings, new(90, 400));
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
        Check((bool)Read(Members(group)[1]!, "RestoreOnStartup")!, "short render gap keeps open member");
        Frame(20);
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
            var expected = new Vector2(name.EndsWith("Left") ? -2560 : -32, name.StartsWith("Bottom") ? 948 : -420);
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
                Check(Active(icon) && !Active(host) && icon.Size.X == icon.Size.Y && icon.Size.X >= 28 && icon.Size.X <= 40 && (icon.Flags & ImGuiWindowFlags.NoBackground) != 0 &&
                     (icon.Flags & ImGuiWindowFlags.NoTitleBar) != 0, tag + " full-width host removed");
                var pos = icon.Pos;
                var v = ImGui.GetMainViewport();
                var expected = v.WorkPos + new Vector2(name.EndsWith("Left") ? 0 : v.WorkSize.X - icon.Size.X, name.StartsWith("Bottom") ? v.WorkSize.Y - icon.Size.Y : 0);
                Check(Vector2.Distance(pos, expected) < 1.5f, tag + " button at " + pos);
                var origin = pos + new Vector2(name.EndsWith("Left") ? 0 : icon.Size.X,
                    name.StartsWith("Bottom") ? icon.Size.Y : 0);
                var vertices = icon.DrawList.VtxBuffer;
                bool atCorner = false, horizontal = false, vertical = false, triangleOnly = vertices.Size > 0;
                bool black = true, translucent = false;
                for (int index = 0; index < vertices.Size; ++index)
                {
                    var color = vertices[index].Col;
                    black &= (color & 0x00FFFFFFu) == 0;
                    translucent |= (color >> 24) is > 0 and < 255;
                    var d = Vector2.Abs(vertices[index].Pos - origin);
                    // Allow for the antialiasing fringe at the ends of the diagonal.
                    triangleOnly &= d.X + d.Y <= icon.Size.X + 3;
                    atCorner |= d.X < 1 && d.Y < 1;
                    horizontal |= d.X >= icon.Size.X - 2 && d.Y < 1;
                    vertical |= d.Y >= icon.Size.Y - 2 && d.X < 1;
                }
                Check(triangleOnly && atCorner && horizontal && vertical, tag + " drawn triangle reaches both screen edges");
                Check(black && translucent, tag + " black triangle has a translucent fill");
                Check(Equals(Read(g, "Bounds"), beforeHide) && Equals(Read(g, "WindowMode"), Mode(mode)) && Equals(Read(g, "RestoreBounds"), previous) &&
                    Equals(Read(g, "SelectedMemberId"), selection) && Snapshot(g) == state, tag + " saved geometry and member states");
                ImGui.GetIO().AddMousePosEvent(900, 8); Frame(2);
                var hovered = ImGui.GetCurrentContext().HoveredWindow;
                Check(hovered.Handle == null || (hovered.ID != host.ID && hovered.ID != icon.ID), tag + " no click interception at center top");
                Run("SetHidden", true); Frame(3);
                Check(!Active(icon) && !Active(host), tag + " global hide removes corner button");
                Run("SetHidden", false); Frame(4);
                var inner = new Vector2(name.EndsWith("Left") ? 0.25f : 0.75f, name.StartsWith("Bottom") ? 0.75f : 0.25f);
                var transparent = icon.Pos + icon.Size * (Vector2.One - inner);
                Click(transparent);
                Check(Active(icon) && !Active(host), tag + " transparent half does not expand");
                var transparentHover = ImGui.GetCurrentContext().HoveredWindow;
                Check(transparentHover.Handle == null || transparentHover.ID != icon.ID, tag + " transparent half releases hover");
                var point = icon.Pos + icon.Size * inner;
                Write(config, "CornerButtonHoverOnly", true);
                Frame(3);
                Check(Active(icon) && icon.DrawList.VtxBuffer.Size == 0, tag + " hidden while outside the triangle");
                ImGui.GetIO().AddMousePosEvent(point.X, point.Y); Frame(3);
                Check(icon.DrawList.VtxBuffer.Size > 0, tag + " reveals the toggle on hover");
                Click(point);
                Check(Active(icon) && icon.Pos == pos && Active(host) && !host.Collapsed && !host.HasCloseButton &&
                    Equals(Read(g, "Bounds"), beforeHide) && Equals(Read(g, "WindowMode"), Mode(mode)) &&
                    Snapshot(g) == state, tag + " click restores original layout without a close hitbox");
                Check(icon.DrawList.VtxBuffer.Size > 0, tag + " triangle stays visible under stationary mouse");
                Click(point);
                Check(Active(icon) && !Active(host) && Groups.Count == 1 && Prompt(0),
                    tag + " click at the same point collapses instead of closing");
                Click(point);
                ImGui.GetIO().AddMousePosEvent(900, 400); Frame(3);
                Check(Active(host) && icon.DrawList.VtxBuffer.Size == 0, tag + " hover only applies while expanded too");
                Write(config, "CornerButtonHoverOnly", false); Frame(3);
                Check(icon.DrawList.VtxBuffer.Size > 0, tag + " disabling hover only restores the triangle immediately");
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
        var firstPoint = Expand(g).Pos;
        var secondPoint = Expand(second).Pos;
        Click(firstPoint + Expand(g).Size * 0.75f);
        Check(Active(host) && Expand(g).Pos == firstPoint && Expand(second).Pos == secondPoint &&
            Read(second, "Collapsed") is true, "other corner toggle stays put when first group opens");
        Click(firstPoint + Expand(g).Size * 0.75f);
        Check(!Active(host) && Expand(g).Pos == firstPoint && Expand(second).Pos == secondPoint &&
            Read(second, "Collapsed") is true, "same point collapses only the first group");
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
        Write(config, "CornerButtonHoverOnly", true);
        Groups.Add(saved);
        var loaded = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(config), T("Configuration"))!;
        var g = ((IList)Read(loaded, "Groups")!)[0]!;
        Groups[0] = g;
        Check(Read(loaded, "CornerButtonHoverOnly") is true &&
            Read(Activator.CreateInstance(T("Configuration"))!, "CornerButtonHoverOnly") is false,
            "hover visibility is optional and survives saving");
        Write(config, "CornerButtonHoverOnly", false);
        Check((bool)Read(loaded, "HideToCorner")! && (bool)Read(loaded, "ConfirmGroupClose")! &&
            Equals(Read(loaded, "ExpandCorner"), Corner("TopRight")), "both switches and corner survive saving");
        Run("SetStartupHold", true);
        Run("BeginStartupLayout", (object)Array.CreateInstance(T("ManagedMember"), 0));
        Frame(10);
        var icon = Expand(g);
        var name = (string)Read(g, "NativeName")!;
        Check(Active(icon) && !Active(ImGuiP.FindWindowByName(name)) && icon.Pos.X + icon.Size.X == 3440 && icon.Pos.Y == 0, "3440x1440 starts collapsed without a full-width host");
        var rapid = icon.Pos + new Vector2(icon.Size.X - 10, 10);
        io.AddMousePosEvent(rapid.X, rapid.Y); Frame(3);
        io.AddMouseButtonEvent(0, true); Frame();
        io.AddMouseButtonEvent(0, false); Frame();
        io.AddMouseButtonEvent(0, true); Frame();
        io.AddMouseButtonEvent(0, false); Frame(3);
        Check(Active(icon) && !Active(ImGuiP.FindWindowByName(name)) && Groups.Count == 1 && Prompt(0),
            "rapid consecutive clicks at former top-right close location collapse without a prompt");
        Write(config, "ExpandCorner", Corner("BottomLeft"));
        Frame(3);
        Check(icon.Pos.X == 0 && icon.Pos.Y + icon.Size.Y == 1440, "corner change applies while hidden");
        Run("Release", g); Frame(3);
        Check(Prompt(1), "hidden group can request close confirmation");
        Button(false);
        Check(Prompt(0) && Groups.Count == 1 && Active(icon) && !Active(ImGuiP.FindWindowByName(name)), "cancel keeps corner state");
        Click(icon.Pos + icon.Size * new Vector2(0.25f, 0.75f));
        var host = ImGuiP.FindWindowByName(name);
        Check(Active(host) && !host.Collapsed && host.Size.X == 3440 && Snapshot(g) == Snapshot(saved), "expand at launch preserves all sixteen closed member states");
        var style = ImGui.GetStyle();
        var closeX = host.WindowPadding.X + ImGui.CalcTextSize("还原").X + ImGui.CalcTextSize("全屏").X +
            style.FramePadding.X * 4 + style.ItemSpacing.X * 3.5f + 8;
        Click(host.Pos + new Vector2(closeX, host.WindowPadding.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 6));
        Check(Prompt(1) && Active(host) && Groups.Count == 1, "separate toolbar close still requests confirmation");
        Button(false);
        Click(icon.Pos + icon.Size * new Vector2(0.25f, 0.75f));
        Check(Active(icon) && !Active(host) && Prompt(0), "click same triangle to hide after cancelling close");
        Write(config, "ConfirmGroupClose", false);
        Run("Release", g); Frame(3);
        Check(!Active(icon) && Groups.Count == 0, "remove collapsed group also removes button");
        Write(config, "HideToCorner", false);
        io.DisplaySize = screen;
        monitors[0] = original;
        Frame(2);
    }
    static void TestFavoriteMembers()
    {
        var g = MakeAB();
        var member = Members(g)[1]!;
        var before = Snapshot(g);
        var legacy = JsonConvert.DeserializeObject("""{"NativeName":"Old","RestoreOnStartup":false}""", T("ManagedMember"))!;
        Check(!(bool)Read(legacy, "Favorite")! && !(bool)Read(legacy, "NeedsRestore")!, "old closed entries default to ordinary windows");
        Write(member, "Favorite", true);
        Frame(5);
        Check(Snapshot(g) == before && !(bool)Read(member, "NeedsRestore")!, "checking a favorite does not open it in this session");
        Write(g, "SelectedMemberId", Id("Member A"));
        var saved = JsonConvert.SerializeObject(g);
        Run("Release", g); Frame(4);
        g = JsonConvert.DeserializeObject(saved, T("ManagedGroup"))!;
        Groups.Add(g);
        member = Members(g)[1]!;
        var prepare = T("WindowManagerModule").GetMethod("PrepareStartup", BindingFlags.Static | BindingFlags.NonPublic)!;
        var boot = Enum.Parse(prepare.GetParameters()[1].ParameterType, "Boot");
        prepare.Invoke(null, [config, boot]);
        Check((bool)Read(member, "Favorite")! && (bool)Read(member, "NeedsRestore")! && Snapshot(g) == before,
            "boot includes the saved favorite without claiming it opened");
        Check(!JsonConvert.SerializeObject(g).Contains("FavoritePending"), "startup request is not persisted");
        Run("SetStartupHold", true);
        Frame(4);
        Check((bool)Read(mgr, "StartupHoldActive")! && Snapshot(g) == before, "favorite does not create a phantom tab");
        openB = true;
        Frame(4);
        Check((bool)Read(member, "HasRendered")! && !(bool)Read(member, "NeedsRestore")! &&
            (bool)Read(member, "RestoreOnStartup")!, "startup parking recognizes a self-opening favorite");
        Run("BeginStartupLayout", (object)Array.CreateInstance(T("ManagedMember"), 0));
        Frame(4);
        Check(Equals(Read(g, "SelectedMemberId"), Id("Member A")), "extra startup window keeps previous tab selected");
        Run("RevealWindow", "Member B"); Frame(4);
        Check(Equals(Read(g, "SelectedMemberId"), Id("Member B")), "manual show selects an already-open favorite");
        openB = false;
        Frame(40);
        Check(Snapshot(g) == before && !(bool)Read(member, "NeedsRestore")! && (bool)Read(member, "Favorite")!,
            "manual close of favorite lasts until next game boot");
        Run("Minimize", g); Frame(4);
        Run("RevealWindow", "Member A"); Frame(4);
        Check(Snapshot(g) == before, "unfold does not reopen a closed favorite");
        Write(member, "Favorite", false);
        var ordinary = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(g), T("ManagedGroup"))!;
        Run("Release", g); Frame(4);
        Groups.Add(ordinary);
        prepare.Invoke(null, [config, boot]);
        Check(!(bool)Read(Members(ordinary)[1]!, "NeedsRestore")!, "unchecking restores ordinary closed behavior on next boot");
        var settings = Activator.CreateInstance(T("ManagedMember"))!;
        Write(settings, "NativeName", "多屏窗口管理###LocalToolkit.WinMan.Settings");
        Write(settings, "RestoreOnStartup", false);
        Members(ordinary).Add(settings);
        Run("Minimize", ordinary); Frame(4);
        Check((bool)Read(ordinary, "Collapsed")!, "old toolkit title in collapsed group");
        openSettings = true;
        Run("RevealWindow", Settings); Frame(4);
        Check(!(bool)Read(ordinary, "Collapsed")! && Equals(Read(ordinary, "SelectedMemberId"), Id(Settings)),
            "manual command reveals the old toolkit title before its first draw");
        Run("Release", ordinary); Frame(4);
        openSettings = false;
    }

    static void TestShutdown()
    {
        var shuttingDown = false;
        Write(mgr, "IsUnloading", (Func<bool>)(() => shuttingDown));
        Run("Initialize");
        var g = MakeAB();
        Write(Members(g)[1]!, "Favorite", true);
        var baseline = Snapshot(g);
        openA = false;
        Frame(12);
        Run("SetHidden", true); Frame(70);
        Run("SetHidden", false); Frame(12);
        Check(Snapshot(g) == baseline, "hidden frames do not count toward a close");
        var loggingOut = mgr.GetType().GetField("LoggingOut", B)!;
        loggingOut.SetValue(mgr, true); Frame(80);
        loggingOut.SetValue(mgr, false); Frame(12);
        Check(Snapshot(g) == baseline, "logout pauses inference and resets the missing-frame timer");
        Frame(28);
        Check(!(bool)Read(Members(g)[0]!, "RestoreOnStartup")!, "ordinary closure is tracked again after canceled logout");
        openA = true; Frame(5);
        Check(Snapshot(g) == baseline, "manual reopen is tracked");
        ImGui.GetIO().DeltaTime = 1f / 240;
        openA = false; Frame(21);
        Check(Snapshot(g) == baseline, "88 ms of absent frames before shutdown at 240 FPS do not close windows");
        var count = saves;
        shuttingDown = true;
        Frame(260);
        Check(Snapshot(g) == baseline && saves == count, "late render callbacks after framework shutdown cannot save false closes");
        Run("Dispose");
        Check(Snapshot(g) == baseline && (bool)Read(Members(g)[1]!, "Favorite")! && saves == count,
            "exit preserves mixed states and favorites without overwriting the backup");
    }

    static void TestDutyGuideTitle()
    {
        const string key = "###AutoShowDutyGuide-GuideWindow";
        const string old = "欧米茄时空狭缝 阿尔法幻境4";
        const string current = "神龙梦幻歼灭战";
        const string fallback = "副本提示";
        var choose = T("DutyGuideTitle").GetMethod("Select", BindingFlags.Static | BindingFlags.NonPublic)!;
        string Pick(uint zone, uint rowZone, string? name) => (string)choose.Invoke(null, [zone, rowZone, name])!;
        Check(Pick(730, 801, old) == fallback && Pick(0, 0, old) == fallback, "reject previous duty and loading territory");
        Check(Pick(730, 730, null) == fallback && Pick(730, 730, " ") == fallback &&
            Pick(730, 730, "x###wrong") == fallback, "missing or unsafe duty names cannot replace stable ID");
        var member = Activator.CreateInstance(T("ManagedMember"))!;
        Write(member, "NativeName", old + key);
        Check((string)Run("MemberTitle", member)! == fallback, "do not show imported duty during transition");
        var show = true;
        void DrawGuide()
        {
            ImGui.NewFrame();
            DrawMember(old + key, ref show, new(25, 35));
            ImGui.EndFrame();
        }
        DrawGuide();
        DrawGuide();
        var windowId = Id(old + key);
        Write(mgr, "DutyName", Pick(730, 730, current));
        var candidate = ((IEnumerable)Run("Candidates")!).Cast<object>().Single(c => (uint)Read(c, "Id")! == windowId);
        Check((string)Read(candidate, "Title")! == current, "available windows use current duty despite cached native name");
        Run("Import", windowId, null);
        DrawGuide();
        DrawGuide();
        var group = Groups[0]!;
        var guide = Members(group)[0]!;
        var selected = Read(group, "SelectedMemberId");
        var count = saves;
        foreach (var (zone, name) in new[] { (730u, current), (556u, "禁忌城邦玛哈"), (679u, "神龙歼灭战"), (801u, old) })
        {
            Write(mgr, "DutyName", Pick(zone, zone, name));
            DrawGuide();
            Check((string)Run("MemberTitle", guide)! == name && Id(name + key) == windowId &&
                (uint)Read(guide, "WindowId")! == windowId && Equals(Read(group, "SelectedMemberId"), selected),
                $"duty {zone} changes display label, never window identity or selection");
        }
        Check(saves == count && (string)Read(guide, "NativeName")! == old + key, "no layout rewrite on duty name change");
        Write(mgr, "DutyName", current);
        Write(member, "NativeName", old + key + "Settings");
        Check((string)Run("MemberTitle", member)! == old, "similarly named settings window remains unchanged");
        Write(mgr, "DutyName", fallback);
        DrawGuide();
        Check((string)Run("MemberTitle", guide)! == fallback, "leaving a duty clears its label");
        Run("RestoreAll");
        DrawGuide();
        Frame(3);
    }

    static void Test()
    {
        Run("SetStartupHold", true);
        Check(!(bool)Read(mgr, "StartupHoldActive")!, "empty layout does not park settings off screen");
        Run("Initialize");
        Frame(3);
        Check(!(bool)Read(config, "ConfirmGroupClose")! && !(bool)Read(config, "HideToCorner")!, "both new settings are opt-in");
        TestDutyGuideTitle();
        TestFavoriteMembers();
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
            var logger = DispatchProxy.Create(dal.GetType("Dalamud.Plugin.Services.IPluginLog", true)!, typeof(Log));
            void CreateManager()
            {
                config = Activator.CreateInstance(T("Configuration"))!;
                Write(config, "RefreshMonitors", false);
                var dispatcher = RuntimeHelpers.GetUninitializedObject(T("RenderDispatcher"));
                var ctor = T("DockManager").GetConstructors(B).Single(c => c.GetParameters()[0].ParameterType == config.GetType());
                mgr = ctor.Invoke([config, (Action)(() => saves++), logger, dispatcher, null]);
            }
            TestFrameStats();
            TestRestoreSchedule(dal);
            TestCombatOptionDefaults();
            TestAutoSprint();
            TestAutoPotion(dal);
            TestAutoGearset();
            TestPartySupport();
            TestPartySupportLock(dal);
            TestAllianceHealing(dal);
            TestAllianceLock();
            TestAllianceReceipts();
            TestPveAttackReceipts();
            TestAlliancePolicy();
            TestTankHealTiming();
            TestRaiseManagement();
            TestDeveloperModeNotice(dal);
            TestToolboxHelp();
            TestLayout();
            TestLauncher();
            TestLauncherDispatch();
            TestPvpUi();
            TestDiagnosticPrivacy();
            CreateManager();
            Test();
            CreateManager();
            TestShutdown();
            CreateManager();
            TestHiddenWindows();
            TestSeparateViewports(CreateManager);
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
