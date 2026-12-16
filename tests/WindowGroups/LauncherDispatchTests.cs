using System.Collections;
using Dalamud.Bindings.ImGui;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static unsafe partial class Program
{
    // Dispatch runs on the next framework update. The provider may have been
    // unloaded, replaced or lost a UI handler between the click and that update.
    static void TestLauncherDispatch()
    {
        var type = T("WindowManagerModule");
        var queue = type.GetMethod("QueueLaunch", B)!;
        var update = type.GetMethod("UpdateLauncher", B)!;
        var plugin = queue.GetParameters()[0].ParameterType;
        var manifest = plugin.GetProperty("Manifest")!.PropertyType;
        var installed = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(plugin))!;
        var requests = new List<string>();
        var instance = RuntimeHelpers.GetUninitializedObject(type);
        FieldInfo Field(string name) => type.GetField(name, B)!;
        void Service(string name, Func<string, object?[], object?>? handler = null)
        {
            var field = Field(name);
            field.SetValue(instance, RestoreProxy.CreateService(field.FieldType, handler));
        }
        Field("config").SetValue(instance, Activator.CreateInstance(T("Configuration")));
        Service("pi", (method, _) => method == "get_InstalledPlugins" ? installed : null);
        Service("log");
        Service("framework");
        Service("condition");

        object Entry(string tag, Guid id, string internalName = "Sample", bool dev = false,
            bool loaded = true, bool main = true, bool settings = true)
        {
            var data = RestoreProxy.CreateService(manifest, (method, _) => method switch
            {
                "get_WorkingPluginId" => id,
                "get_InternalName" => internalName,
                "get_Name" => "同名插件",
                _ => null,
            });
            return RestoreProxy.CreateService(plugin, (method, _) =>
            {
                switch (method)
                {
                    case "get_Manifest": return data;
                    case "get_Name": return "同名插件";
                    case "get_InternalName": return internalName;
                    case "get_IsDev": return dev;
                    case "get_IsLoaded": return loaded;
                    case "get_HasMainUi": return main;
                    case "get_HasConfigUi": return settings;
                    case "OpenMainUi": requests.Add(tag + ".main"); break;
                    case "OpenConfigUi": requests.Add(tag + ".settings"); break;
                }
                return null;
            });
        }

        void Click(object target, bool settings)
        {
            requests.Clear();
            queue.Invoke(instance, [target, settings]);
            Check(requests.Count == 0, "launcher queues the click outside plugin draw callbacks");
        }
        void Tick(bool logout = false) => update.Invoke(instance, [logout]);
        void Replace(params object[] entries)
        {
            installed.Clear();
            foreach (var entry in entries) installed.Add(entry);
        }

        var id = Guid.NewGuid();
        var old = Entry("old", id);
        var current = Entry("active", id);
        var other = Entry("other", Guid.NewGuid());
        var dev = Entry("dev", Guid.NewGuid(), dev: true);
        Replace(other, old, dev);
        Click(old, false);
        Replace(other, dev, current);
        Tick();
        Tick();
        Check(requests.SequenceEqual(["active.main"]), "left click resolves the live installation once, even after reordering");
        Click(dev, true);
        Tick();
        Check(requests.SequenceEqual(["dev.settings"]), "right click opens the selected developer plugin settings");

        void Skip(string test, bool settings, params object[] replacements)
        {
            Replace(current);
            Click(current, settings);
            Replace(replacements);
            Tick();
            Tick();
            Check(requests.Count == 0, test);
        }

        Skip("removed plugin is not opened", false);
        Skip("ambiguous duplicate installations do not dispatch", false, current, Entry("duplicate", id));
        Skip("another installation with the same name does not inherit a click", true, other, dev);
        Skip("a different internal name with the same GUID does not inherit a click", true, Entry("wrong", id, "Another"));
        Skip("a developer build cannot replace a regular installation", false, Entry("wrong", id, dev: true));
        Skip("plugin unloaded after click", true, Entry("disabled", id, loaded: false));
        Skip("missing settings does not fall back to main", true, Entry("mainOnly", id, settings: false));
        Skip("missing main does not fall back to settings", false, Entry("configOnly", id, main: false));
        Replace(current);
        Click(current, false);
        Tick(logout: true);
        Tick();
        Check(requests.Count == 0, "logging out discards the click instead of replaying it on login");

        var match = type.GetMethod("LauncherMember", B)!;
        var groups = (IList)Read(Field("config").GetValue(instance)!, "Groups")!;
        var group = Activator.CreateInstance(T("ManagedGroup"))!;
        groups.Add(group);
        var members = (IList)Read(group, "Members")!;
        object AddWindow(string owner, string native)
        {
            var member = Activator.CreateInstance(T("ManagedMember"))!;
            Write(member, "OwnerInternalName", owner);
            Write(member, "NativeName", native);
            members.Add(member);
            return member;
        }
        var act = Entry("act", Guid.NewGuid(), "DalamudActCompat");
        AddWindow("DalamudActCompat", "统计###DalamudActCompatMeter");
        var center = AddWindow("DalamudActCompat", "控制面板###DalamudActCompatControlCenter");
        Check(ReferenceEquals(center, match.Invoke(instance, [act, true])) &&
            ReferenceEquals(center, match.Invoke(instance, [act, false])), "control center instead of meter");
        var boss = Entry("bm", Guid.NewGuid(), "BossMod");
        AddWindow("BossMod", "Boss module");
        var bossSettings = AddWindow("BossMod", "Boss Mod Settings");
        Check(ReferenceEquals(bossSettings, match.Invoke(instance, [boss, true])) &&
            match.Invoke(instance, [boss, false]) == null, "BossMod radar never mistaken for main window");
        var mainWindow = AddWindow("Sample", "示例###Sample");
        var configWindow = AddWindow("Sample", "示例###Sample.Config");
        Check(ReferenceEquals(mainWindow, match.Invoke(instance, [current, false])) &&
            ReferenceEquals(configWindow, match.Invoke(instance, [current, true])), "matching main and config for same owner");
        AddWindow("Sample", "其他###Sample.Settings");
        Check(match.Invoke(instance, [current, true]) == null, "ambiguous settings use installer event");
        Write(group, "Open", false);
        Check(match.Invoke(instance, [current, false]) == null, "closed group does not intercept plugin opening");

        // Render the whole grid in memory without an installer or a GPU.
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new(1540, 1152);
            io.DeltaTime = 1f / 60;
            io.Fonts.AddFontDefault();
            io.Fonts.Build();
            var iconCache = (IDisposable)Activator.CreateInstance(T("LauncherIcons"), true)!;
            iconCache.Dispose();
            Field("launcherIcons").SetValue(instance, iconCache);
            var list = Field("launcherEntries");
            list.SetValue(instance, Array.CreateInstance(list.FieldType.GetElementType()!, 0));
            var grid = type.GetMethod("DrawLauncher", B)!;
            installed.Clear();
            for (var i = 0; i < 24; i++)
                installed.Add(Entry("row" + i, Guid.NewGuid(), "Row" + i, loaded: i % 5 != 0));
            var prefs = Activator.CreateInstance(kit.GetType("LocalToolkit.Configuration", true)!)!;
            Field("preferences").SetValue(instance, kit.GetType("LocalToolkit.ToolboxPreferences", true)!
                .GetConstructors(B).Single().Invoke([prefs, (Action<object>)(_ => throw new Exception("unexpected save"))]));
            foreach (var width in new[] { 310, 820 })
            foreach (var names in new[] { true, false })
            foreach (var filter in new[] { "", "row13", "no match" })
            {
                Write(prefs, "LauncherShowNames", names);
                Field("launcherFilter").SetValue(instance, filter);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(10, 10));
                ImGui.SetNextWindowSize(new(width, 760));
                ImGui.Begin("Launcher matrix");
                try
                {
                    grid.Invoke(instance, null);
                    Check(((Array)list.GetValue(instance)!).Length == 24 && Field("launcherListError").GetValue(instance) == null &&
                        requests.Count == 0, "rendering installed, unavailable and filtered rows never invokes an entry");
                }
                finally { ImGui.End(); ImGui.EndFrame(); }
            }
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }

        var configOnly = Entry("settings", id, main: false);
        Replace(configOnly);
        Click(configOnly, true);
        Tick();
        Check(requests.SequenceEqual(["settings.settings"]), "settings-only plugin still opens from the right half");
        Click(configOnly, true);
        Field("disposed").SetValue(instance, true);
        Tick();
        Check(requests.Count == 0, "toolkit unloaded before dispatch");
    }
}
