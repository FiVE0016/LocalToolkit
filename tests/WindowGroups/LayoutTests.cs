using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;

internal static unsafe partial class Program
{
    static void TestLayout()
    {
        const BindingFlags fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var ui = kit.GetType("LocalToolkit.ToolboxUi", true)!;
        var theme = ui.GetNestedType("Theme", BindingFlags.NonPublic)!;
        var jump = ui.GetField("Jump", fields)!;
        var oldJump = jump.GetValue(null);
        var help = kit.GetType("LocalToolkit.ToolboxHelp", true)!;
        var links = (object[])kit.GetType("LocalToolkit.ToolLink", true)!.GetField("All", fields)!.GetValue(null)!;
        object Link(string name, string registry = "ToolboxHelp")
        {
            var topic = kit.GetType("LocalToolkit." + registry, true)!.GetField(name, fields)!.GetValue(null);
            return links.Single(link => ReferenceEquals(Read(link, "Topic"), topic));
        }
        string Title(object link) => (string)Read(Read(link, "Topic")!, "Title")!;
        foreach (var key in new[] { "MarketHover", "MarketSplitQuality" })
        {
            var market = Link(key, "MaintenanceHelpTopics");
            Check(Read(market, "Page")!.ToString() == "Items" && (string?)Read(market, "Header") == "国服比价",
                "market hover and quality search open the market panel");
        }
        var launcher = Link("Launcher", "MaintenanceHelpTopics");
        Check(Read(launcher, "Page")!.ToString() == "Launcher" && Title(launcher).Contains("插件速启"),
            "launcher search and favorites target the plugin grid");
        var gearset = Link("BestGearset", "MaintenanceHelpTopics");
        Check(Read(gearset, "Page")!.ToString() == "Items" &&
            (string?)Read(gearset, "Header") == "套装更新" && Title(gearset).Contains("最强装备"),
            "gearset search and favorites open the gearset panel");
        var potion = Link("PotionCombatOnly", "MaintenanceHelpTopics");
        Check(Read(potion, "Page")!.ToString() == "Items" &&
            (string?)Read(potion, "Header") == "自动喝药" && Title(potion) == "仅在战斗中自动喝药",
            "combat-only potion search and favorite open the potion panel");
        var notice = Link("DeveloperModeNotice", "MaintenanceHelpTopics");
        Check(Read(notice, "Page")!.ToString() == "Maintenance" &&
            (string?)Read(notice, "Header") == "启动与退出" && Title(notice) == "隐藏开发者模式提示",
            "developer notice search and favorite open the startup panel");
        var stats = Link("PvpStats");
        var combat = Link("SheathedAutomation");
        var support = Link("PartySupport");
        Check(Read(support, "Page")!.ToString() == "Combat" &&
            (string?)Read(support, "Header") == "手动目标优先" && Title(support) == "选中队友时优先支援并继续攻击",
            "party support search and favorites lead to manual target priority");
        var type = kit.GetType("LocalToolkit.Configuration", true)!;
        var original = Activator.CreateInstance(type)!;
        HashSet<string> Favorites(object c) => (HashSet<string>)Read(c, "FavoriteTools")!;
        object Copy() => type.GetMethod("Copy", B)!.Invoke(original, null)!;
        Favorites(original).Add(Title(combat));
        Check(Read(original, "LauncherShowNames") is true, "launcher names on by default");
        Write(original, "LauncherShowNames", false);
        var copy = Copy();
        Check(Read(copy, "LauncherShowNames") is false, "launcher name preference copied");
        Favorites(copy).Remove(Title(combat));
        Favorites(copy).Add(Title(stats));
        Check(Favorites(original).SetEquals([Title(combat)]) && Favorites(copy).SetEquals([Title(stats)]),
            "editing a copied favorites set leaves the original untouched");
        Write(original, "FavoriteTools", null!);
        Check(Favorites(Copy()).Count == 0, "a missing saved favorites collection becomes an empty set");

        // Bypass the module constructor and keep all navigation state in memory.
        var module = T("WindowManagerModule");
        var settings = RuntimeHelpers.GetUninitializedObject(module);
        void Set(string field, object value) => module.GetField(field, B)!.SetValue(settings, value);
        var draw = module.GetMethod("DrawSettings", B)!.CreateDelegate<Action>(settings);
        var results = module.GetMethod("DrawResults", B)!.CreateDelegate<Action>(settings);
        void Navigate(object link) => module.GetMethod("Navigate", B)!.Invoke(settings, [Read(link, "Page"), link]);
        Set("orderDrag", Activator.CreateInstance(T("ListDragController"))!);
        Set("open", true);
        Set("search", "");
        Set("preferences", kit.GetType("LocalToolkit.ToolboxPreferences", true)!.GetConstructors(B).Single()
            .Invoke([copy, (Action<object>)(_ => throw new Exception("Unexpected preferences write"))]));
        var opened = false;
        Set("drawCombat", (Action)(() =>
        {
            opened = (bool)ui.GetMethod("Header", fields)!.Invoke(null, ["收刀暂停", ImGuiTreeNodeFlags.None])!;
            if (opened) help.GetMethod("Inline", fields)!.Invoke(null, [Read(combat, "Topic")]);
        }));

        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new(1280, 960);
            io.DeltaTime = 1f / 60;
            io.Fonts.AddFontDefault();
            io.Fonts.Build();
            io.FontGlobalScale = 1.5f;
            jump.SetValue(null, null);

            // Use the real "FirstUseEver" size on frame one, then resize that same window.
            var themed = false;
            ImGuiWindowPtr Render(float width)
            {
                ImGui.NewFrame();
                try
                {
                    if (ImGuiP.FindWindowByName(Settings).Handle != null)
                        ImGui.SetWindowSize(Settings, new Vector2(width, 650), ImGuiCond.Always);
                    var style = ImGui.GetStyle();
                    var before = (style.WindowPadding, style.FramePadding, style.ItemSpacing, style.ButtonTextAlign,
                        *ImGui.GetStyleColorVec4(ImGuiCol.Button), vars: context.StyleVarStack.Size, colors: context.ColorStack.Size);
                    using ((IDisposable)Activator.CreateInstance(theme)!)
                    {
                        themed |= context.StyleVarStack.Size > before.vars && context.ColorStack.Size > before.colors;
                        draw();
                    }
                    var after = (style.WindowPadding, style.FramePadding, style.ItemSpacing, style.ButtonTextAlign,
                        *ImGui.GetStyleColorVec4(ImGuiCol.Button), context.StyleVarStack.Size, context.ColorStack.Size);
                    if (before != after) throw new Exception("Settings theme leaked into the host context");
                    return ImGuiP.FindWindowByName(Settings);
                }
                finally { ImGui.EndFrame(); }
            }

            Render(940);
            var wide = Render(940);
            var children = wide.DC.ChildWindows;
            Check(Active(wide) && children.Size == 2 && Active(children[0]) && Active(children[1]) &&
                children[0].Pos.X + children[0].Size.X <= children[1].Pos.X &&
                children[1].Size.X > children[0].Size.X && children[1].DC.ChildWindows.Size == 1,
                "wide settings separate the navigation rail from the active content");
            var narrow = Render(500);
            children = narrow.DC.ChildWindows;
            Check(Active(narrow) && children.Size == 1 && Active(children[0]) &&
                children[0].Size.X > narrow.Size.X * .85f && children[0].DC.ChildWindows.Size == 1 &&
                children[0].Pos.Y > narrow.InnerRect.Min.Y + ImGui.GetFrameHeight(),
                "narrow settings move navigation above a full-width content area");

            string Results()
            {
                ImGui.NewFrame();
                ImGui.SetNextWindowSize(new Vector2(650, 600));
                ImGui.Begin("Offline search");
                try
                {
                    ImGuiP.LogToBuffer(0);
                    try
                    {
                        results();
                        return Encoding.UTF8.GetString(context.LogBuffer.Buf.AsSpan());
                    }
                    finally { ImGui.LogFinish(); }
                }
                finally { ImGui.End(); ImGui.EndFrame(); }
            }

            Set("search", "  /LTPVP STATS  ");
            var commands = Results();
            Check(commands.Contains(Title(stats)) && !commands.Contains(Title(combat)),
                "search finds a command regardless of case or surrounding spaces");
            Set("search", "no-such-offline-option");
            Check(Results().Contains("没有找到"), "an unmatched search shows a useful empty state");
            Set("search", "");
            Set("favorites", true);
            var saved = Results();
            Check(saved.Contains(Title(stats)) && !saved.Contains(Title(combat)),
                "favorites list contains only the saved topic");
            Set("favorites", false);
            Set("search", Title(combat));
            Check(Results().Contains(Title(combat)), "search returns the requested combat setting");
            Navigate(combat);
            Render(940);
            Check(opened && Read(settings, "page")?.ToString() == "Combat" && Read(settings, "search") is "" &&
                Read(settings, "destination") == null && jump.GetValue(null) == null,
                "navigating to a result opens its combat header and consumes the pending jump");
            Set("favorites", true);
            Navigate(Link("Ordering", "WindowHelpTopics"));
            Check(Read(settings, "page")?.ToString() == "Windows" && Read(settings, "windowTab") is 2 &&
                Read(settings, "favorites") is false, "navigation leaves favorites and selects the ordering tab");
            Navigate(Link("CornerButtonHoverOnly", "WindowHelpTopics"));
            Check(Read(settings, "page")?.ToString() == "Windows" && Read(settings, "windowTab") is 1,
                "hover-only triangle search result opens behavior settings");
            Navigate(Link("ConfirmGroupClose", "WindowHelpTopics"));
            Check(Read(settings, "windowTab") is 1, "behavior settings open the correct window tab");
            Check(themed && context.StyleVarStack.Size == 0 && context.ColorStack.Size == 0,
                "toolbox colors and layout styles are scoped to the settings window");
        }
        finally
        {
            jump.SetValue(null, oldJump);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }
}
