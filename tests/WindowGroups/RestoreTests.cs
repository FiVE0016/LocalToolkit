using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static unsafe partial class Program
{
    // Drive the production scheduler with a virtual clock and in-memory plugin entries.
    // Every synthetic member has a known owner, so no ownership correction or file save is needed.
    static void TestRestoreSchedule(Assembly dal)
    {
        var module = T("WindowManagerModule");
        var prepare = module.GetMethod("PrepareStartup", BindingFlags.Static | BindingFlags.NonPublic)!;
        var reason = prepare.GetParameters()[1].ParameterType;
        var boot = Enum.Parse(reason, "Boot");
        var reload = Enum.Parse(reason, Enum.GetNames(reason).Contains("Reload") ? "Reload" :
            Enum.GetNames(reason).First(n => n != "Boot"));
        var update = module.GetMethod("UpdateWindowRestore", B)!;
        var observe = T("ManagedMember").GetMethod("ObserveRender", B)!;
        var start = DateTime.UnixEpoch;
        var pluginType = dal.GetType("Dalamud.Plugin.IExposedPlugin", true)!;
        var plugins = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(pluginType))!;
        var unloaded = new HashSet<string>();
        var requests = new List<string>();
        var messages = new List<string>();
        var layout = Activator.CreateInstance(T("Configuration"))!;
        var group = Activator.CreateInstance(T("ManagedGroup"))!;
        object instance = null!;
        Write(group, "Collapsed", true);
        ((IList)Read(layout, "Groups")!).Add(group);

        object Add(string owner, bool favorite, bool wasOpen = false, string? title = null)
        {
            var member = Activator.CreateInstance(T("ManagedMember"))!;
            Write(member, "NativeName", title ?? owner);
            Write(member, "OwnerInternalName", owner);
            Write(member, "RestoreOnStartup", wasOpen);
            Write(member, "Favorite", favorite);
            Members(group).Add(member);
            return member;
        }

        void Plugin(string id, bool main = true, bool settings = false)
        {
            plugins.Add(RestoreProxy.CreateService(pluginType, (method, _) =>
            {
                switch (method)
                {
                    case "get_InternalName":
                    case "get_Name": return id;
                    case "get_IsLoaded": return !unloaded.Contains(id);
                    case "get_HasMainUi": return main;
                    case "get_HasConfigUi": return settings;
                    case "OpenMainUi": requests.Add(id + ".main"); break;
                    case "OpenConfigUi": requests.Add(id + ".settings"); break;
                }
                return null;
            }));
        }

        bool Prepare(object loadReason) => (bool)prepare.Invoke(null, [layout, loadReason])!;
        Action<int> Schedule(object loadReason)
        {
            requests.Clear();
            instance = RuntimeHelpers.GetUninitializedObject(module);
            FieldInfo Field(string name) => module.GetField(name, B)!;
            void Service(string name, Func<string, object?[], object?>? handler = null)
            {
                var field = Field(name);
                field.SetValue(instance, RestoreProxy.CreateService(field.FieldType, handler));
            }
            Field("config").SetValue(instance, layout);
            Field("open").SetValue(instance, Prepare(loadReason));
            Field("restoreAt").SetValue(instance, start);
            foreach (var name in new[] { "restoredEntries", "deferredRestore", "restoreRetries", "unloadedPluginsSince" })
                Field(name).SetValue(instance, Activator.CreateInstance(Field(name).FieldType));
            Service("log", (_, args) =>
            {
                foreach (var arg in args)
                    if (arg is object[] fields) messages.AddRange(fields.OfType<string>());
                    else if (arg is string text) messages.Add(text);
                return null;
            });
            Service("framework");
            Service("condition");
            Service("pi", (method, _) => method == "get_InstalledPlugins" ? plugins : null);
            Service("commands", (method, args) =>
            {
                if (method != "ProcessCommand") return null;
                requests.Add((string)args[0]!);
                return true;
            });
            return seconds => update.Invoke(instance, [start.AddSeconds(seconds)]);
        }

        void Draw(object member) => observe.Invoke(member, [true, 1, 0.0]);
        void DrawThenClose(object member)
        {
            Draw(member);
            for (int frame = 2; frame <= 12; frame++)
                observe.Invoke(member, [false, frame, frame * 0.05]);
            Check(!(bool)Read(member, "RestoreOnStartup")! && (bool)Read(member, "Favorite")!,
                "closing a favorite changes only its last open state");
        }

        var self = Add("LocalToolkit", true, title: "自用工具箱###LocalToolkit.WinMan.Settings");
        Check(!Prepare(reload) && Prepare(boot), "closed favorite toolkit opens on game boot only");
        Write(self, "Favorite", false);
        Check(!Prepare(boot), "closed ordinary toolkit remains closed");
        Members(group).Clear();

        foreach (var id in new[] { "Favorite", "Closed", "SelfOpened", "AlreadyClosed", "NeverDrawn", "Removed" })
            Plugin(id);
        Plugin("Previous", settings: true);
        Plugin("NoUi", main: false);
        var favorite = Add("Favorite", true, title: "本地化标题###stable");
        Add("Closed", false);
        var previous = Add("Previous", false, true, "Previous Settings");
        var selfOpened = Add("SelfOpened", true);
        Add("SelfOpened", true, title: "Second tab of the same main UI");
        var alreadyClosed = Add("AlreadyClosed", true);
        var noUi = Add("NoUi", true);
        var neverDrawn = Add("NeverDrawn", true);
        var removed = Add("Removed", true);
        var installer = Add("", true, title: "插件安装器###xlplugininstaller");
        var tick = Schedule(boot);
        Draw(selfOpened);
        DrawThenClose(alreadyClosed);
        tick(2);
        Check(requests.Count == 0, "initial grace period");
        tick(3);
        Check(requests.Order().SequenceEqual(new[] { "Favorite.main", "Previous.settings", "NeverDrawn.main",
            "Removed.main", "/xlplugins" }.Order()), "favorites plus previous open state, no duplicate opens or missing UI calls");
        Check((bool)Read(group, "Collapsed")!, "startup requests preserve a collapsed group");
        Check(messages.Any(s => s.StartsWith("成员#")) &&
              !messages.Any(s => s.Contains("本地化标题") || s.Contains("###stable") || s.Contains("Previous Settings")),
              "restore diagnostics identify members without logging user-defined window names");
        Check(!(bool)Read(noUi, "NeedsRestore")!, "missing UI does not leave a stale favorite request");
        DrawThenClose(favorite);
        Draw(previous);
        Draw(installer);
        Members(group).Remove(removed);
        tick(7);
        Check(requests.Count == 5, "no early retry");
        tick(8);
        tick(15);
        Check(requests.Count == 6 && requests[^1] == "NeverDrawn.main",
            "only the missing window retries once after five seconds, never a closed or removed member");
        Check(!(bool)Read(neverDrawn, "NeedsRestore")!, "final retry releases the pending favorite");

        Members(group).Clear();
        var late = Add("Late", true);
        var registeredLater = Add("RegisteredLater", true);
        var timedOut = Add("TimedOut", true);
        Plugin("Late", main: false, settings: true);
        Plugin("TimedOut");
        unloaded.UnionWith(["Late", "TimedOut"]);
        tick = Schedule(boot);
        tick(3);
        tick(8);
        Check(requests.Count == 0, "unloaded plugins are deferred");
        unloaded.Remove("Late");
        tick(9);
        Check(requests.SequenceEqual(["Late.settings"]), "late favorite uses the only available settings entry");
        DrawThenClose(late);
        Plugin("RegisteredLater");
        tick(10);
        Check(requests.SequenceEqual(["Late.settings", "RegisteredLater.main"]), "known owner appears after the initial scan");
        Draw(registeredLater);
        tick(14);
        tick(60);
        unloaded.Remove("TimedOut");
        tick(61);
        Check(requests.Count == 2 && !(bool)Read(timedOut, "NeedsRestore")!, "deferred close cancels retry and expired requests stay expired");

        Members(group).Clear();
        Add("Favorite", true);
        tick = Schedule(reload);
        tick(3);
        tick(8);
        Check(requests.Count == 0, "toolkit reload does not reopen a closed favorite");

        Members(group).Clear();
        var hidden = Add("Favorite", true);
        tick = Schedule(boot);
        tick(3);
        var dock = RuntimeHelpers.GetUninitializedObject(T("DockManager"));
        module.GetField("manager", B)!.SetValue(instance, dock);
        var hide = T("DockManager").GetMethod("SetHidden", B)!;
        hide.Invoke(dock, [true]);
        tick(8);
        hide.Invoke(dock, [false]);
        tick(8);
        Draw(hidden);
        tick(9);
        Check(requests.SequenceEqual(["Favorite.main"]), "global hide pauses toggles through the first visible frame");
    }
}

public class RestoreProxy : DispatchProxy
{
    private Func<string, object?[], object?>? handler;

    public static object CreateService(Type service, Func<string, object?[], object?>? handler)
    {
        var proxy = (RestoreProxy)Create(service, typeof(RestoreProxy));
        proxy.handler = handler;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var type = method!.ReturnType;
        return handler?.Invoke(method.Name, args ?? []) ??
            (type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null);
    }
}
