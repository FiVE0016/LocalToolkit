using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;

internal static unsafe partial class Program
{
    static void TestLauncher()
    {
        var host = Assembly.Load("Dalamud");
        var cache = host.GetType("Dalamud.Interface.Internal.Windows.PluginImageCache", true)!;
        var local = host.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin", true)!;
        var request = kit.GetType("LocalToolkit.PluginIconCache", true)!
            .GetMethod("FindIconRequest", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [cache, local]) as MethodInfo;
        Check(request?.ReturnType == typeof(bool) && request.GetParameters().Length is 4 or 5,
            "launcher supports the live installer's icon queue");
        var tile = T("LauncherGrid").GetMethod("DrawTile", BindingFlags.NonPublic | BindingFlags.Static)!;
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

            foreach (var scale in new[] { 1f, 1.5f })
            foreach (var names in new[] { true, false })
            {
                io.FontGlobalScale = scale;
                var side = 64 * scale;
                var width = (names ? 136 : 88) * scale;
                var label = $"Launcher tile names={names}, scale={scale}";
                Vector2 origin = default;

                // Isolated ImGui input with a missing icon, no plugin calls or live windows.
                void Gesture(string test, int expected, float x, float y = .5f, float? releaseX = null,
                    int button = 0, bool loaded = true, bool main = true, bool settings = true)
                {
                    var actions = new List<int>();
                    void Frame()
                    {
                        ImGui.NewFrame();
                        ImGui.SetNextWindowPos(new(40, 40));
                        ImGui.SetNextWindowSize(new(420, 320));
                        ImGui.Begin("Offline launcher", ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize);
                        try
                        {
                            origin = ImGui.GetCursorScreenPos() + new Vector2((width - side) / 2, 0);
                            var result = (int)tile.Invoke(null,
                                ["Sample plugin", "SP", loaded, main, settings, names, width, side, null])!;
                            if (result != 0) actions.Add(result);
                        }
                        finally { ImGui.End(); ImGui.EndFrame(); }
                    }

                    Frame();
                    io.AddMousePosEvent(origin.X + x * side, origin.Y + y * side);
                    Frame();
                    io.AddMouseButtonEvent(button, true);
                    Frame();
                    if (releaseX.HasValue)
                    {
                        io.AddMousePosEvent(origin.X + releaseX.Value * side, origin.Y + y * side);
                        Frame();
                    }
                    io.AddMouseButtonEvent(button, false);
                    Frame();
                    Frame();
                    Check(expected == 0 ? actions.Count == 0 : actions.Count == 1 && actions[0] == expected,
                        $"{label}: {test} (expected {expected}, received [{string.Join(",", actions)}])");
                }

                foreach (var loaded in new[] { true, false })
                foreach (var main in new[] { true, false })
                foreach (var settings in new[] { true, false })
                {
                    var entries = $"loaded={loaded}, main={main}, config={settings}";
                    Gesture("left " + entries, loaded && main ? 1 : 0, .25f,
                        loaded: loaded, main: main, settings: settings);
                    Gesture("right " + entries, loaded && settings ? 2 : 0, .75f,
                        loaded: loaded, main: main, settings: settings);
                }
                Gesture("right mouse on left", 0, .25f, button: 1);
                Gesture("right mouse on right", 0, .75f, button: 1);
                Gesture("drag from main to config", 0, .25f, releaseX: .75f);
                Gesture("drag from config to main", 0, .75f, releaseX: .25f);
                Gesture("caption area", 0, .5f, y: 1.15f);
                Gesture("left margin", 0, -.08f);
                Gesture("right margin", 0, 1.08f);
            }
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }
}
