using System.Reflection;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    // ReadOnlySpan<uint> cannot cross MethodInfo.Invoke. Close this delegate over
    // the actual RadarCue enum from the tested plugin and call its compiled scanner.
    private delegate TCue RadarScan<TCue>(long now, uint job, ReadOnlySpan<uint> enemies,
        TCue enabled, bool independent) where TCue : struct, Enum;

    private static void ReplayRadarSounds<TCue>(object settings) where TCue : struct, Enum
    {
        const int enter = 1, exit = 2, stay = 4;
        (int Ms, uint[] Enemies, int Priority, int Independent, int WithoutStay)[] scans = [
            (0,    [11],     enter, enter,                enter),
            (100,  [11, 12], 0,     enter,                enter),
            (250,  [12],     0,     exit,                 exit),
            (999,  [13],     0,     enter | exit,         enter),
            (1000, [14],     stay,  enter | exit | stay,  enter),
            (1100, [14, 15], 0,     enter,                enter),
            (1500, [15],     0,     exit,                 exit),
            (2000, [15],     stay,  stay,                 0),
            (2050, [],       exit,  exit,                 exit)
        ];
        var independent = (bool)Read(settings, "PvpRadarIndependentSounds")!;
        var type = kit.GetType("LocalToolkit.PvpRadarAlert", true)!;
        void Replay()
        {
            var scanner = Activator.CreateInstance(type, true)!;
            var observe = type.GetMethod("Observe", B)!.CreateDelegate<RadarScan<TCue>>(scanner);
            var enabled = (TCue)Read(settings, "RadarCues")!;
            var withStay = (bool)Read(settings, "PvpRadarStaySound")!;
            foreach (var scan in scans)
            {
                var expected = independent ? scan.Independent : withStay ? scan.Priority : scan.WithoutStay;
                var actual = Convert.ToInt32(observe(10000L + scan.Ms, 19, scan.Enemies, enabled, independent));
                Check(actual == expected, $"radar independent={independent} stay={withStay} +{scan.Ms}ms " +
                    $"expected {expected}, got {actual}");
            }
        }
        Replay();
        if (!independent)
        {
            // The caller supplies a private JSON reload, never the live picker preferences.
            Write(settings, "PvpRadarStaySound", false);
            Replay();
        }
    }

    static void TestPvpUi()
    {
        const BindingFlags fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var panel = kit.GetType("LocalToolkit.MaintenancePanel", true)!;
        var saved = panel.GetFields(fields).Where(f => !f.IsInitOnly && !f.IsLiteral &&
            (f.Name.StartsWith("pvp", StringComparison.Ordinal) || f.Name.StartsWith("radar", StringComparison.Ordinal))).ToDictionary(f => f, f => f.GetValue(null));
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new(1280, 1024);
            io.DeltaTime = 1f / 60;
            io.Fonts.AddFontDefault();
            io.Fonts.Build();

            // No plugin constructor, commands, service subscriptions or game data.
            var type = kit.GetType("LocalToolkit.PvpCombatModule", true)!;
            var combat = RuntimeHelpers.GetUninitializedObject(type);
            void Set(string field, object? value) => type.GetField(field, B)!.SetValue(combat, value);
            Set("currentStats", "");
            Set("previousStats", "");
            Set("state", "离线循环状态");
            Set("wrathMode", Activator.CreateInstance(kit.GetType("LocalToolkit.PvpWrathMode", true)!, true));
            var report = type.GetMethod("DrawMatchReport", B)!.CreateDelegate<Action>(combat);
            var line = type.GetNestedType("MatchLine", BindingFlags.NonPublic)!;
            var view = type.GetNestedType("MatchView", BindingFlags.NonPublic)!;
            object Snapshot(bool finished)
            {
                var rows = Array.CreateInstance(line, 2);
                rows.SetValue(Activator.CreateInstance(line, ["圣盾阵", 13, 12, 0, 1, 0, 2, 13980L]), 0);
                rows.SetValue(Activator.CreateInstance(line, ["强盾猛击", 16, 9, 1, 4, 2, 9, 36323L]), 1);
                return Activator.CreateInstance(view, [finished, rows, finished ? "旧槽值" : "当前槽值",
                    "休整诊断样本", "循环诊断样本", !finished])!;
            }

            string Draw(string title, float width, Action draw, int columns = 0, bool expand = false)
            {
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(20, 20));
                ImGui.SetNextWindowSize(new(width, 920));
                ImGui.Begin(title);
                try
                {
                    var window = ImGuiP.GetCurrentWindow();
                    if (expand)
                        foreach (var label in new[] { "拒绝与未确认明细", "循环等待与技能推荐", "军用圣灵药判断" })
                            window.StateStorage.SetInt(window.GetID(label), 1);
                    ImGuiP.LogToBuffer(0);
                    try
                    {
                        draw();
                        if (columns != 0)
                        {
                            var table = ImGuiP.TableFindByID(window.GetID(columns == 8 ? "##allHits" : "##hits"));
                            Check(!table.IsNull && table.ColumnsCount == columns && table.CurrentRow == 2,
                                $"{title} renders a header and two rows in {columns} columns");
                        }
                        return Encoding.UTF8.GetString(context.LogBuffer.Buf.AsSpan());
                    }
                    finally { ImGui.LogFinish(); }
                }
                finally { ImGui.End(); ImGui.EndFrame(); }
            }

            var empty = Draw("Empty PvP report", 340, report);
            Check(empty.Contains("还没有对战记录") && !empty.Contains("自动操作"), "no synthetic match before combat");
            Set("previousView", Snapshot(true));
            var narrow = Draw("Previous PvP report", 330, report, 5, true);
            Check(narrow.Contains("上一场") && narrow.Contains("旧槽值") && narrow.Contains("未接入游戏拒绝事件") &&
                narrow.Contains("拒绝与未确认明细") && narrow.Contains("强盾猛击　1 / 4 / 2") &&
                narrow.Contains("循环诊断样本") && narrow.Contains("休整诊断样本"),
                "compact report preserves rejection detail, observer warning and both diagnostics");
            Set("currentView", Snapshot(false));
            var wide = Draw("Current PvP report", 850, report, 8);
            Check(wide.Contains("本场") && wide.Contains("当前槽值") && !wide.Contains("旧槽值") &&
                !wide.Contains("未接入游戏拒绝事件") && !wide.Contains("拒绝与未确认明细") &&
                wide.Contains("本地拒绝") && wide.Contains("游戏拒绝") && wide.Contains("圣盾阵") &&
                wide.Contains("强盾猛击") && wide.Contains("尝试 29") && wide.Contains("确认 21") &&
                wide.Contains("拒绝 6") && wide.Contains("未确认 2") && wide.Contains("命中 11 人次") &&
                wide.Contains(50303L.ToString("N0")), "current match takes precedence with accurate totals and full headers");

            // Only ClassJob.RowId is read. A null Excel module prevents resolving a live sheet.
            var objects = type.GetField("objects", B)!.FieldType;
            var player = objects.GetProperty("LocalPlayer")!.PropertyType;
            var job = player.GetInterfaces().Append(player).Select(t => t.GetProperty("ClassJob"))
                .First(p => p != null)!.PropertyType;
            var row = Activator.CreateInstance(job, [null, 19u, null]);
            var local = RestoreProxy.CreateService(player, (name, _) => name == "get_ClassJob" ? row : null);
            Set("objects", RestoreProxy.CreateService(objects, (name, _) => name == "get_LocalPlayer" ? local : null));
            var cfg = Activator.CreateInstance(kit.GetType("LocalToolkit.Configuration", true)!)!;
            var writes = 0;
            var prefs = kit.GetType("LocalToolkit.ToolboxPreferences", true)!.GetConstructors(B).Single()
                .Invoke([cfg, (Action<object>)(_ => writes++)]);
            Set("<Preferences>k__BackingField", prefs);
            var help = kit.GetType("LocalToolkit.ToolboxHelp", true)!;
            string Page(string topic)
            {
                panel.GetMethod("SelectPvpTopic", fields)!.Invoke(null, [help.GetField(topic, fields)!.GetValue(null)]);
                return Draw(topic, 690, () => panel.GetMethod("DrawPvp", fields)!.Invoke(null, [null, combat]));
            }
            Check(Page("PvpStats").Contains("当前槽值") && Page("PvpFocusFire").Contains("跟随队友集火") &&
                Page("PvpAutoGuard").Contains("自动自愈"), "PvP search opens stats, targeting and survival pages");
            Check(Read(cfg, "PvpSealRockMount") is false && Page("PvpSealRockMount").Contains("尘封秘岩移动时自动上坐骑"),
                "mount search opens survival without enabling the rotation");
            cfg.GetType().GetProperty("PvpSealRockMount")!.SetValue(cfg, true);
            Check(Page("PvpSealRockMount").Contains("改用随机坐骑") &&
                Page("PvpSealRockMount").Contains("100 米内有存活敌方玩家") && Read(combat, "RotationEnabled") is false,
                "active mount preference exposes mount choices without enabling the rotation");
            cfg.GetType().GetProperty("PvpSealRockMount")!.SetValue(cfg, false);
            Check(Read(cfg, "PvpStartEnabled") is false && Page("PvpStartEnabled").Contains("登录或重载时开启 PvP 自动循环"),
                "startup preference is available and opt-in");
            cfg.GetType().GetProperty("PvpStartEnabled")!.SetValue(cfg, true);
            Check(Page("PvpStartEnabled").Contains("登录或重载时开启 PvP 自动循环") && Read(combat, "RotationEnabled") is false,
                "changing startup mode does not override a live pause");
            cfg.GetType().GetProperty("PvpStartEnabled")!.SetValue(cfg, false);
            foreach (var key in new[] { "PvpExecute", "PvpPredictGuard", "PvpFastCadence", "PvpSmartFocus", "PvpSmartBurst", "PvpSmartLimit", "PvpEnemyWatch", "PvpRetreat", "PvpRadar", "PvpTacticalHud" })
            {
                var tactical = Page(key);
                Check(Read(cfg, key) is false && tactical.Contains("自动斩杀") &&
                    tactical.Contains("优化技能衔接") && tactical.Contains("显示战术浮层"),
                    $"Tactics search {key} without changing saved options");
            }
            var guardPage = Page("PvpAvoidGuarded");
            Check(Read(cfg, "PvpAvoidGuarded") is true && guardPage.Contains("跳过防御中的敌人") &&
                guardPage.Contains("斩杀与生存"), "guarded target filtering defaults on and is searchable in tactics");
            Write(cfg, "PvpAvoidGuarded", false);
            var manualGuardPage = Page("PvpManualGuard");
            var legacyGuard = JsonConvert.DeserializeObject("""{"Version":18,"PvpAvoidGuarded":false}""", cfg.GetType())!;
            Check(Read(cfg, "PvpManualGuard") is false && Read(legacyGuard, "PvpManualGuard") is false &&
                manualGuardPage.Contains("斩杀与生存") && manualGuardPage.Contains("手动按键防御保护") &&
                manualGuardPage.Contains("跳过防御中的敌人") && Read(combat, "RotationEnabled") is false,
                "manual guard is searchable and opt-in for new and existing configurations even with auto guard filtering off");
            var burstPage = Page("PvpBurstAfterGuard");
            Check(Read(cfg, "PvpBurstAfterGuard") is true && Read(legacyGuard, "PvpBurstAfterGuard") is true &&
                burstPage.Contains("斩杀与生存") && burstPage.Contains("大招只打已交防的敌人") &&
                burstPage.Contains("手动按键防御保护") && Read(legacyGuard, "PvpAvoidGuarded") is false,
                "burst after guard defaults on independently and can be found even when the ordinary filter is disabled");
            Check(Page("PvpAvoidGuarded").Contains("跳过防御中的敌人") && Read(cfg, "PvpAvoidGuarded") is false &&
                Read(cfg, "PvpPredictGuard") is false && writes == 0,
                "opening the tactics page preserves disabled guarded target filtering and defensive settings");
            Write(cfg, "PvpAvoidGuarded", true);
            var snapshot = Activator.CreateInstance(kit.GetType("LocalToolkit.PvpAwareness", true)!, true)!;
            Set("<Awareness>k__BackingField", snapshot);
            void Observe(string method, params object[] args) =>
                snapshot.GetType().GetMethod(method, B)!.Invoke(snapshot, args);
            var overlay = panel.GetMethod("DrawTacticalHud", fields)!;
            var hudExtent = Vector2.Zero;
            int Vertices(HashSet<uint>? colors = null)
            {
                ImGui.NewFrame();
                try
                {
                    var fg = ImGui.GetForegroundDrawList(ImGui.GetMainViewport());
                    var before = fg.VtxBuffer.Size;
                    var active = ImGui.IsAnyItemActive();
                    overlay.Invoke(null, [combat]);
                    Check(ImGui.IsAnyItemActive() == active, "Tactical HUD does not take interaction");
                    if (colors != null)
                    {
                        var vertices = fg.VtxBuffer;
                        var min = new Vector2(float.PositiveInfinity);
                        var max = new Vector2(float.NegativeInfinity);
                        for (var i = before; i < vertices.Size; i++)
                        {
                            colors.Add(vertices[i].Col);
                            min = Vector2.Min(min, vertices[i].Pos);
                            max = Vector2.Max(max, vertices[i].Pos);
                        }
                        hudExtent = max - min;
                    }
                    return fg.VtxBuffer.Size - before;
                }
                finally { ImGui.EndFrame(); }
            }
            string[] hudFlags = ["PvpTacticalHud", "PvpRadar", "PvpEnemyWatch", "PvpPredictGuard", "PvpRetreat"];
            foreach (var flag in hudFlags) cfg.GetType().GetProperty(flag)!.SetValue(cfg, true);
            Check(Read(cfg, "PvpRadarLocked") is true && Read(cfg, "PvpRadarSize") is 100 &&
                Read(cfg, "PvpRadarSound") is false && Read(cfg, "PvpRadarFollowCamera") is false,
                "radar defaults to locked, original scale, fixed orientation and no sound");
            void TestRadarSounds()
            {
                const string master = "PvpRadarSound", independent = "PvpRadarIndependentSounds",
                    visible = "PvpRadarSoundVisibleOnly";
                (string Id, string Toggle, int Default, int Choice)[] sounds = [
                    ("PvpRadarSoundId", "PvpRadarEnterSound", 1, 16),
                    ("PvpRadarExitSoundId", "PvpRadarExitSound", 2, 10),
                    ("PvpRadarStaySoundId", "PvpRadarStaySound", 3, 7)
                ];
                object Load(string json) => JsonConvert.DeserializeObject(json, cfg.GetType())!;
                bool Defaults(object settings, int enter) => Read(settings, independent) is false &&
                    Read(settings, visible) is false &&
                    sounds.All(s => Read(settings, s.Toggle) is true &&
                        Equals(Read(settings, s.Id), s.Default == 1 ? enter : s.Default));
                Check(Defaults(cfg, 1) && Defaults(Load("{}"), 1), "default radar channels and sound IDs");
                var oldOn = Load("""{"PvpRadarSound":true,"PvpRadarSoundId":14}""");
                var oldOff = Load("""{"PvpRadarSound":false,"PvpRadarSoundId":9}""");
                Check(Read(oldOn, master) is true && Defaults(oldOn, 14) &&
                    Read(oldOff, master) is false && Defaults(oldOff, 9),
                    "legacy JSON keeps the alert switch and uses its saved sound for entering range");

                var choices = sounds.ToDictionary(s => s.Id, s => s.Choice);
                foreach (var sound in sounds)
                {
                    var test = Load(JsonConvert.SerializeObject(choices));
                    bool OnlyThisChanged(object settings, int expected) =>
                        sounds.All(s => Equals(Read(settings, s.Id), s.Id == sound.Id ? expected : s.Choice));
                    for (var id = 1; id <= 16; id++)
                    {
                        Write(test, sound.Id, id);
                        Check(OnlyThisChanged(test, id), $"{sound.Id} accepts game sound {id} independently");
                    }
                    foreach (var invalid in new[] { int.MinValue, -1, 0, 17, int.MaxValue })
                    {
                        Write(test, sound.Id, 16);
                        Write(test, sound.Id, invalid);
                        var malformed = new Dictionary<string, int>(choices) { [sound.Id] = invalid };
                        Check(OnlyThisChanged(test, sound.Default) &&
                            OnlyThisChanged(Load(JsonConvert.SerializeObject(malformed)), sound.Default),
                            $"{sound.Id} rejects {invalid} and restores only its own default");
                    }
                }
                string[] flags = [.. sounds.Select(s => s.Toggle), master, independent, visible];
                var current = Load(JsonConvert.SerializeObject(choices));
                Write(current, "PvpRadar", true);
                Write(current, "PvpTacticalHud", true);
                for (var mask = 0; mask < (1 << flags.Length); mask++)
                {
                    for (var i = 0; i < flags.Length; i++) Write(current, flags[i], (mask & (1 << i)) != 0);
                    var copy = cfg.GetType().GetMethod("Copy", B)!.Invoke(current, null)!;
                    var loaded = Load(JsonConvert.SerializeObject(copy));
                    Check(flags.Select((key, i) => Equals(Read(loaded, key), (mask & (1 << i)) != 0)).All(v => v) &&
                        sounds.All(s => Equals(Read(loaded, s.Id), s.Choice)),
                        $"copy and JSON preserve all three radar sounds and independent switches for mask {mask}");
                    // Enter, Exit, Stay are the low three bits. Playback priority and visibility
                    // filters never alter which channels the user enabled.
                    Check(Convert.ToInt32(Read(loaded, "RadarCues")) == ((mask & 8) == 0 ? 0 : mask & 7),
                        $"master controls active radar cue channels for mask {mask}");
                }
                foreach (var gate in new[] { "PvpRadar", "PvpTacticalHud" })
                {
                    Write(current, gate, false);
                    Check(Convert.ToInt32(Read(current, "RadarCues")) == 0 && Read(current, master) is true,
                        $"disabling {gate} pauses all cues without clearing the sound switch");
                    Write(current, gate, true);
                }
            }
            TestRadarSounds();
            foreach (var key in new[] { "PvpRadarLayout", "PvpRadarRange", "PvpRadarSound" })
                Check(Page(key).Contains("战场雷达"), $"radar settings search opens tactics for {key}");
            Check(Vertices() == 0, "Tactical HUD hidden outside live matches");
            var cameraMethod = type.GetMethod("RadarViewDirection", fields)!;
            bool CameraPoints(Matrix4x4 matrix, Vector2 expected)
            {
                object?[] args = [matrix, null];
                var ok = (bool)cameraMethod.Invoke(null, args)!;
                return ok == (expected != default) && args[1] is Vector2 axis && Vector2.Distance(axis, expected) < .0001f;
            }
            Check(CameraPoints(Matrix4x4.Identity, -Vector2.UnitY) &&
                CameraPoints(Matrix4x4.CreateLookAt(Vector3.Zero, new Vector3(1, -2, 0), Vector3.UnitY), Vector2.UnitX),
                "radar follows camera yaw regardless of pitch");
            Check(CameraPoints(Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitY, -Vector3.UnitZ), -Vector2.UnitY)
                && CameraPoints(default, default) && CameraPoints(new Matrix4x4 { M13 = float.NaN }, default),
                "overhead camera uses screen right and invalid views fall back to fixed bearing");
            Write(cfg, "PvpRadarFollowCamera", true);
            Page("PvpRadarLayout");
            panel.GetField("radarPreview", fields)!.SetValue(null, true);
            Check(Vertices() > 0 && !((bool)Read(snapshot, "Active")!), "preview renders without camera services or a live match");
            Check(Vertices() == 0, "preview expires on leaving the tactics page");
            Write(cfg, "PvpRadarFollowCamera", false);
            Observe("Begin", 10000L, 0f);
            for (uint i = 1; i <= 3; ++i)
                Observe("Add", i, 21u, 3f, 5f * i, 85, true, true, false, false, Type.Missing);
            Observe("Complete", 30);
            Check(Vertices() > 0, "Tactical HUD draws contacts and retreat cues");
            ImGuiWindowPtr DragWindow() => ImGuiP.FindWindowByName("###LocalToolkit.Pvp.RadarDrag");
            Check(!Active(DragWindow()), "locked radar has no mouse window");

            // Exercise a real ImGui drag in an isolated preferences copy, without a camera or game services.
            var radarCfg = cfg.GetType().GetMethod("Copy", B)!.Invoke(cfg, null)!;
            var radarWrites = 0;
            var radarPrefs = prefs.GetType().GetConstructors(B).Single()
                .Invoke([radarCfg, (Action<object>)(_ => radarWrites++)]);
            void RadarFrame()
            {
                ImGui.NewFrame();
                try { overlay.Invoke(null, [combat]); }
                finally { ImGui.EndFrame(); }
            }
            Set("<Preferences>k__BackingField", radarPrefs);
            try
            {
                Write(radarCfg, "PvpRadarLocked", false);
                Write(radarCfg, "PvpRadarX", 50f);
                Write(radarCfg, "PvpRadarY", 50f);
                Write(radarCfg, "PvpRadarAngle", 137.5f);
                Write(radarCfg, "PvpRadarSize", 50);
                RadarFrame(); RadarFrame();
                var drag = DragWindow();
                Check(Active(drag), "unlocked radar exposes a drag surface");
                var smallWidth = drag.Size.X;
                Write(radarCfg, "PvpRadarSize", 250);
                RadarFrame(); RadarFrame();
                Check(drag.Size.X > smallWidth, "radar drag surface follows the configured scale");
                var center = drag.Pos + drag.Size * .5f;
                io.AddMousePosEvent(center.X, center.Y); RadarFrame();
                io.AddMouseButtonEvent(0, true); RadarFrame();
                io.AddMousePosEvent(center.X - 40, center.Y + 30); RadarFrame();
                io.AddMousePosEvent(center.X - 80, center.Y + 60); RadarFrame();
                Check(radarWrites == 0, "radar drag preview does not save intermediate positions");
                io.AddMouseButtonEvent(0, false); RadarFrame(); RadarFrame();
                var moved = Read(radarPrefs, "Current")!;
                Check(radarWrites == 1 && (float)Read(moved, "PvpRadarX")! is >= 0 and < 50 &&
                    (float)Read(moved, "PvpRadarY")! is > 50 and <= 100 &&
                    Read(moved, "PvpRadarAngle") is 137.5f && Read(moved, "PvpRadarSize") is 250,
                    "one radar drag persists both normalized coordinates once and preserves scale and angle");
                void DragToCorner(Vector2 target)
                {
                    // Grab the visible portion even when the previous drag left most of the map off-screen.
                    var visibleMin = Vector2.Max(drag.Pos, Vector2.Zero);
                    var visibleMax = Vector2.Min(drag.Pos + drag.Size, io.DisplaySize);
                    var grab = (visibleMin + visibleMax) * .5f;
                    io.AddMousePosEvent(grab.X, grab.Y); RadarFrame();
                    io.AddMouseButtonEvent(0, true); RadarFrame();
                    io.AddMousePosEvent(target.X, target.Y); RadarFrame();
                    io.AddMouseButtonEvent(0, false); RadarFrame();
                    RadarFrame(); RadarFrame();
                }
                DragToCorner(new Vector2(8));
                Check(radarWrites == 2 && Active(drag) && drag.Pos.X < 0 && drag.Pos.Y < 0,
                    "radar stays past the top and left edges after releasing the mouse");
                DragToCorner(io.DisplaySize - new Vector2(8));
                var end = drag.Pos + drag.Size;
                Check(radarWrites == 3 && Active(drag) && end.X > io.DisplaySize.X && end.Y > io.DisplaySize.Y,
                    "partially visible radar can be grabbed again and saved past the bottom and right edges");
                Write(Read(radarPrefs, "Current")!, "PvpRadarLocked", true);
                Check(Vertices() > 0 && !Active(DragWindow()) && radarWrites == 3,
                    "relocking keeps the radar visible and removes the drag surface without another save");
                var picker = panel.GetMethod("DrawRadarSoundPicker", fields)!;
                var pickerPos = Vector2.Zero;
                var pickerStep = Vector2.Zero;
                void PickerFrame() => Draw("Radar sound selection", 640, () =>
                {
                    pickerPos = ImGui.GetCursorScreenPos() + new Vector2(20, ImGui.GetFrameHeight() * .5f);
                    pickerStep = Vector2.UnitY * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y);
                    picker.Invoke(null, [combat]);
                });
                void ClickPicker(Vector2 point)
                {
                    io.AddMousePosEvent(point.X, point.Y); PickerFrame();
                    io.AddMouseButtonEvent(0, true); PickerFrame();
                    io.AddMouseButtonEvent(0, false); PickerFrame(); PickerFrame();
                }
                PickerFrame(); PickerFrame();
                ClickPicker(pickerPos);
                var combo = ImGuiP.FindWindowByName("##Combo_00");
                Check(Active(combo) && radarWrites == 3, "opening the sound menu leaves the current choice intact");
                ClickPicker(combo.Pos + combo.WindowPadding + new Vector2(12, 2.5f * ImGui.GetTextLineHeightWithSpacing()));
                var chosen = Read(radarPrefs, "Current")!;
                Check(radarWrites == 4 && Read(chosen, "PvpRadarSoundId") is 3 &&
                    Read(chosen, "PvpRadarExitSoundId") is 2 && Read(chosen, "PvpRadarStaySoundId") is 3 &&
                    Read(chosen, "PvpRadarSound") is false && Read(chosen, "PvpRadarLocked") is true &&
                    Read(chosen, "PvpRadarX") is float x && x > 100 && Read(chosen, "PvpRadarY") is float y && y > 100,
                    "selecting sound 3 saves once without changing alerts, lock or offscreen position");
                for (var soundRow = 1; soundRow <= 2; soundRow++)
                {
                    ClickPicker(pickerPos + soundRow * pickerStep);
                    Check(Active(combo) && radarWrites == soundRow + 3, $"open radar sound row {soundRow + 1} without saving");
                    // The popup scrolls to the previously selected sound on open.
                    ClickPicker(combo.Pos + combo.WindowPadding - combo.Scroll + new Vector2(12,
                        (soundRow + 2.5f) * ImGui.GetTextLineHeightWithSpacing()));
                    chosen = Read(radarPrefs, "Current")!;
                    Check(radarWrites == soundRow + 4 && Read(chosen, "PvpRadarSoundId") is 3 &&
                        Read(chosen, "PvpRadarExitSoundId") is 4 &&
                        Equals(Read(chosen, "PvpRadarStaySoundId"), soundRow == 1 ? 3 : 5) &&
                        Read(chosen, "PvpRadarSound") is false && Read(chosen, "PvpRadarIndependentSounds") is false,
                        $"radar sound row {soundRow + 1} changes only its own ID in one save");
                }
                ClickPicker(pickerPos + 3 * pickerStep);
                chosen = Read(radarPrefs, "Current")!;
                Check(radarWrites == 7 && Read(chosen, "PvpRadarIndependentSounds") is true &&
                    Read(chosen, "PvpRadarSound") is false && Read(chosen, "PvpRadarEnterSound") is true &&
                    Read(chosen, "PvpRadarExitSound") is true && Read(chosen, "PvpRadarStaySound") is true,
                    "independent playback changes neither the master switch nor individual channels");

                // Exercise the same switch in both directions without affecting the drag/range save counter.
                var modeConfig = chosen.GetType().GetMethod("Copy", B)!.Invoke(chosen, null)!;
                Write(modeConfig, "PvpRadarSound", true);
                var modeWrites = 0;
                var modePrefs = prefs.GetType().GetConstructors(B).Single()
                    .Invoke([modeConfig, (Action<object>)(_ => modeWrites++)]);
                var replay = typeof(Program).GetMethod(nameof(ReplayRadarSounds), fields)!
                    .MakeGenericMethod(kit.GetType("LocalToolkit.RadarCue", true)!).CreateDelegate<Action<object>>();
                Set("<Preferences>k__BackingField", modePrefs);
                try
                {
                    foreach (var (independent, expectedWrites) in new[] { (false, 1), (true, 2), (false, 3) })
                    {
                        ClickPicker(pickerPos + 3 * pickerStep);
                        var savedMode = JsonConvert.DeserializeObject(
                            JsonConvert.SerializeObject(Read(modePrefs, "Current")), chosen.GetType())!;
                        Check(modeWrites == expectedWrites && Equals(Read(savedMode, "PvpRadarIndependentSounds"), independent) &&
                            Read(savedMode, "PvpRadarSound") is true && Read(savedMode, "PvpRadarSoundId") is 3 &&
                            Read(savedMode, "PvpRadarExitSoundId") is 4 && Read(savedMode, "PvpRadarStaySoundId") is 5 &&
                            Read(savedMode, "PvpRadarStaySound") is true,
                            $"switch independent mode to {independent}, preserve three sound IDs and save once");
                        replay(savedMode);
                    }
                }
                finally { Set("<Preferences>k__BackingField", radarPrefs); }

                var rangeGetter = chosen.GetType().GetMethod("RadarRangeFor", B)!;
                var combatOffset = chosen.GetType().GetMethod("RotationOffsetFor", B)!;
                int OffsetOf(object settings, uint id, int basic = 0) =>
                    (int)combatOffset.Invoke(settings, [id, basic])!;
                var rangeSetter = chosen.GetType().GetMethod("SetRadarRange", B)!;
                var rangeRestore = chosen.GetType().GetMethod("RestoreRadarRange", B)!;
                var rangesReset = chosen.GetType().GetMethod("ResetRadarRanges", B)!;
                const string rangeOffset = "PvpRadarRangeOffset";
                int RangeOf(object settings, uint id, int basic = 0) =>
                    (int)rangeGetter.Invoke(settings, [id, basic])!;
                void SetRange(object settings, uint id, int value, int basic = 0) =>
                    rangeSetter.Invoke(settings, [id, value, basic]);
                uint[] jobs = [19, 21, 32, 37, 24, 28, 33, 40, 20, 22, 30, 34, 39, 41, 23, 31, 38, 25, 27, 35, 42];
                int JobDefault(uint id) => id switch
                {
                    19 or 21 or 32 or 37 or 20 or 22 or 30 or 34 or 39 or 41 => 5,
                    38 => 15, _ => 25,
                };
                Check(Read(chosen, rangeOffset) is 0, "new radar settings use the original attack distances");
                foreach (var id in jobs)
                {
                    Check(RangeOf(chosen, id) == JobDefault(id), $"offline range for job {id}");
                    SetRange(chosen, id, (int)id + 40);
                }
                var copy = chosen.GetType().GetMethod("Copy", B)!.Invoke(chosen, null)!;
                foreach (var id in jobs)
                {
                    Check(RangeOf(copy, id) == (int)id + 40, $"independent radar setting for job {id}");
                    SetRange(copy, id, 0);
                    Check(RangeOf(copy, id) == JobDefault(id) && RangeOf(chosen, id) == (int)id + 40,
                        $"reset job {id} on a copy without modifying saved values");
                }
                SetRange(copy, 0, 40);
                Check(((Dictionary<uint, int>)Read(copy, "PvpRadarRanges")!).Count == 0,
                    "unknown jobs do not create independent entries");
                Write(copy, rangeOffset, int.MinValue);
                Check(Read(copy, rangeOffset) is -24 && RangeOf(copy, 31) == 1, "clamp invalid negative global offsets");
                Write(copy, rangeOffset, int.MaxValue);
                Check(Read(copy, rangeOffset) is 95 && RangeOf(copy, 21) == 100, "clamp invalid positive global offsets");
                foreach (var shift in new[] { 3, -2, -24, 95 })
                {
                    Write(copy, rangeOffset, shift);
                    foreach (var id in jobs)
                    {
                        Check(RangeOf(copy, id) == Math.Clamp(JobDefault(id) + shift, 1, 100),
                            $"job {id} applies global offset {shift} within the visible range");
                        Check(OffsetOf(copy, id) == shift, $"job {id} uses the saved signed offset even at radar bounds");
                    }
                }
                Write(copy, rangeOffset, 3);
                Check(RangeOf(copy, 21, 11) == 14, "global offset uses the live skill table when available");
                SetRange(copy, 21, 11, 11);
                SetRange(copy, 31, 28, 25);
                Write(copy, rangeOffset, -2);
                Check(RangeOf(copy, 21, 12) == 11 && RangeOf(copy, 31, 25) == 28 && RangeOf(copy, 38) == 13,
                    "explicit values equal to the base or shifted range stay pinned when the offset changes");
                Check(OffsetOf(copy, 21, 12) == -1 && OffsetOf(copy, 31, 25) == 3 && OffsetOf(copy, 38) == -2,
                    "independent jobs use a relative adjustment to each action, others follow the shared edit");
                SetRange(copy, 21, 0, 12);
                Check(OffsetOf(copy, 21, 12) == -2, "unlinking a job override reapplies the current signed offset");
                Check(RangeOf(copy, 21, 12) == 10, "removing one override immediately follows the global offset");
                rangeRestore.Invoke(copy, [31u, 25]);
                Write(copy, rangeOffset, 4);
                Check(RangeOf(copy, 31) == 25 && RangeOf(copy, 21, 12) == 16,
                    "restoring one job with a nonzero offset pins its original range and leaves others linked");
                Write(copy, rangeOffset, 0);
                rangeRestore.Invoke(copy, [31u, 25]);
                Write(copy, rangeOffset, 2);
                Check(RangeOf(copy, 31) == 27, "restoring one job with zero offset clears its override");
                SetRange(copy, 31, 8);
                SetRange(copy, 38, 44);
                rangesReset.Invoke(copy, null);
                Check(jobs.All(id => OffsetOf(copy, id) == 0), "reset also restores every rotation distance");
                Check(Read(copy, rangeOffset) is 0 && ((Dictionary<uint, int>)Read(copy, "PvpRadarRanges")!).Count == 0 &&
                    jobs.All(id => RangeOf(copy, id) == JobDefault(id)) &&
                    Read(copy, "PvpRadarSoundId") is 3 && Read(copy, "PvpRadarLocked") is true,
                    "reset all restores every job and preserves the other radar settings");
                Check(Read(chosen, rangeOffset) is 0 && jobs.All(id => RangeOf(chosen, id) == (int)id + 40),
                    "global and per-job changes on a copy leave the source settings intact");
                SetRange(chosen, 19, 1);
                SetRange(chosen, 31, 100);
                SetRange(chosen, 38, 0);
                Write(chosen, rangeOffset, 3);
                var display = panel.GetMethod("RadarDisplayRange", fields)!;
                int Display(bool isPreview) => (int)display.Invoke(null, [combat, isPreview])!;
                var rangePage = Page("PvpRadarRange");
                Check(rangePage.Contains("职业雷达射程") && rangePage.Contains("恢复本职业默认射程") &&
                    rangePage.Contains("统一增减") && rangePage.Contains("独立设置") && rangePage.Contains("恢复全部默认") &&
                    Display(false) == 1,
                    "range search shows the job editor and the active Paladin uses its own range");
                panel.GetField("radarEditJob", fields)!.SetValue(null, 31u);
                Check(Display(true) == 100 && Display(false) == 1, "another job's preview cannot change live radar");
                Check(OffsetOf(chosen, 31) == 75 && OffsetOf(chosen, 19) == -4 &&
                    Page("PvpRadarRange").Contains("自动循环已保存 +75 米"), "preview shows the edited job's offset only");
                row = Activator.CreateInstance(job, [null, 38u, null]);
                Page("PvpRadarRange");
                Check(Display(false) == 18 && Display(true) == 18,
                    "switching from a pinned job to Dancer applies its default plus the global offset");
                Write(chosen, rangeOffset, -2);
                Check(Display(false) == 13, "the current job tracks subsequent global changes");
                row = Activator.CreateInstance(job, [null, 19u, null]);
                Page("PvpRadarRange");
                Check(Display(false) == 1 && radarWrites == 7 && Read(chosen, "PvpRadarSoundId") is 3 &&
                    Read(chosen, "PvpRadarExitSoundId") is 4 && Read(chosen, "PvpRadarStaySoundId") is 5 &&
                    Read(chosen, "PvpRadarIndependentSounds") is true &&
                    Read(chosen, "PvpRadarSound") is false && Read(chosen, "PvpRadarLocked") is true,
                    "job changes preserve the other job ranges, sound choice and layout without writing");
            }
            finally
            {
                Set("<Preferences>k__BackingField", prefs);
                io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
            }
            // Keep the position, range and save counter of the drag tests isolated.
            void TestRadarAppearance()
            {
                const string style = "PvpRadarStyle", palette = "PvpRadarColors";
                var configType = cfg.GetType();
                var defaults = Read(cfg, palette)!;
                object Load(string json) => JsonConvert.DeserializeObject(json, configType)!;
                foreach (var json in new[] { """{"Version":18}""", """{"PvpRadarStyle":-1,"PvpRadarColors":null}""",
                    """{"PvpRadarStyle":999,"PvpRadarColors":{}}""" })
                {
                    var restored = Load(json);
                    Check(Read(restored, style)?.ToString() == "Classic" && Equals(Read(restored, palette), defaults),
                        "old and malformed radar settings recover classic layout and the default palette");
                }
                string[] keys = ["Flames", "Maelstrom", "Adder", "InRange", "Threat", "Enemy", "Ally",
                    "InnerClear", "InnerAlert", "OuterClear", "OuterAlert"];
                var custom = Activator.CreateInstance(defaults.GetType())!;
                for (var i = 0; i < keys.Length; ++i) Write(custom, keys[i], 0xFF623101u + (uint)i * 0x00040907u);
                uint Color(string key) => (uint)Read(custom, key)!;
                var original = configType.GetMethod("Copy", B)!.Invoke(cfg, null)!;
                Write(original, palette, custom);
                Write(original, "PvpRadarX", 37.5f);
                Write(original, "PvpRadarY", 61.25f);
                Write(original, "PvpRadarAngle", 103f);
                Write(original, "PvpRadarSize", 150);
                Write(original, "PvpPredictGuard", false);
                Write(original, "PvpAutoGuard", false);
                Write(original, "PvpRetreat", false);
                var saves = 0;
                var settings = prefs.GetType().GetConstructors(B).Single().Invoke([original, (Action<object>)(_ => ++saves)]);
                object Current() => Read(settings, "Current")!;
                void Range(int meters) => configType.GetMethod("SetRadarRange", B)!.Invoke(Current(), [19u, meters, 5]);
                Range(20);
                Set("<Preferences>k__BackingField", settings);
                Observe("Reset");
                var page = Page(palette);
                Check(page.Contains("战场雷达") && page.Contains("雷达布局") && page.Contains("雷达配色"),
                    "radar color search opens the correct settings and layout picker");
                var picker = panel.GetMethod("DrawRadarColors", fields)!;
                var swatches = new HashSet<uint>();
                var reset = Vector2.Zero;
                string PaletteFrame() => Draw("Radar color controls", 550, () =>
                {
                    var window = ImGuiP.GetCurrentWindow();
                    window.StateStorage.SetInt(window.GetID("雷达配色"), 1);
                    picker.Invoke(null, [settings]);
                    reset = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) * .5f;
                    var vertices = window.DrawList.VtxBuffer;
                    for (var i = 0; i < vertices.Size; ++i) swatches.Add(vertices[i].Col);
                });
                PaletteFrame();
                Check(PaletteFrame().Contains("恢复默认配色") && keys.All(k => swatches.Contains(Color(k))) && saves == 0,
                    "expanded editor draws all eleven configured swatches without writing settings");
                var seen = new HashSet<uint>();
                bool Shows(params string[] required)
                {
                    seen.Clear();
                    return Vertices(seen) > 0 && required.All(k => seen.Contains(Color(k)));
                }
                Page(palette);
                panel.GetField("radarPreview", fields)!.SetValue(null, true);
                Check(Shows("InRange", "Threat", "InnerAlert", "OuterAlert") && Read(snapshot, "Active") is false,
                    "preview uses the configured contact and ring colors without activating a match");
                panel.GetField("radarPreview", fields)!.SetValue(null, false);
                var team = kit.GetType("LocalToolkit.PvpRadarTeam", true)!;
                void Dot(uint id, float x, bool enemy, bool aimed, string side) =>
                    Observe("Add", id, 21u, x, 0f, 90, enemy, aimed, false, false, Enum.Parse(team, side));
                Observe("Begin", 20000L, 0f);
                Dot(1, 12, true, true, "Flames");
                Dot(2, -20, true, false, "Maelstrom");
                Dot(3, 42, true, false, "Flames");
                Dot(4, -42, true, false, "Maelstrom");
                Dot(5, 60, false, false, "Adder");
                Dot(6, -80, true, false, "Unknown");
                Dot(7, 80, false, false, "Unknown");
                Observe("Complete", 100);

                var stylePicker = panel.GetMethod("DrawRadarStyle", fields)!;
                var button = Vector2.Zero;
                void StyleFrame() => Draw("Radar layout picker", 400, () =>
                {
                    button = ImGui.GetCursorScreenPos() + new Vector2(20, ImGui.GetFrameHeight() * .5f);
                    stylePicker.Invoke(null, [settings, 200f]);
                });
                void Click(Vector2 point, Action frame)
                {
                    io.AddMousePosEvent(point.X, point.Y); frame();
                    io.AddMouseButtonEvent(0, true); frame();
                    io.AddMouseButtonEvent(0, false); frame(); frame();
                }
                var sizes = new List<Vector2>();
                foreach (var name in new[] { "Classic", "Side", "Compact" })
                {
                    if (name != "Classic")
                    {
                        StyleFrame(); StyleFrame();
                        Click(button, StyleFrame);
                        var combo = ImGuiP.FindWindowByName("##Combo_00");
                        Check(Active(combo), "open radar layout picker");
                        Click(combo.Pos + combo.WindowPadding + new Vector2(12,
                            (sizes.Count + .5f) * ImGui.GetTextLineHeightWithSpacing()), StyleFrame);
                    }
                    var loaded = Load(JsonConvert.SerializeObject(Current()));
                    Check(Read(loaded, style)?.ToString() == name && Equals(Read(loaded, palette), custom) &&
                        Read(loaded, "PvpRadarX") is 37.5f && Read(loaded, "PvpRadarY") is 61.25f &&
                        Read(loaded, "PvpRadarAngle") is 103f && Read(loaded, "PvpRadarSize") is 150 &&
                        Read(loaded, "PvpRadarLocked") is true && Read(loaded, "PvpPredictGuard") is false &&
                        Read(loaded, "PvpAutoGuard") is false && saves == sizes.Count,
                        $"{name} survives JSON reload and preserves the independent radar controls");
                    Check(Shows("Threat", "InRange", "InnerAlert", "OuterAlert", "Flames", "Maelstrom", "Adder",
                        "Enemy", "Ally"), $"{name} draws both threat levels and all teams with automatic defense off");
                    sizes.Add(hudExtent);
                }
                Check(sizes[1].X > sizes[0].X && sizes[2].Y < sizes[0].Y,
                    "side layout widens the actual HUD and compact layout reduces its height");
                Range(5);
                Check(Shows("InnerClear", "OuterAlert") && !seen.Contains(Color("Threat")) && !seen.Contains(Color("InRange")),
                    "shrinking reach restores faction colors and leaves just the outer ring alert");
                Observe("Begin", 20100L, 0f);
                Observe("Complete", 100);
                Check(Shows("InnerClear", "OuterClear"), "both rings use their clear colors when no enemies remain");
                PaletteFrame(); PaletteFrame();
                Click(reset, () => PaletteFrame());
                Check(saves == 3 && Equals(Read(Current(), palette), defaults) && Read(Current(), style)?.ToString() == "Compact" &&
                    Read(Current(), "PvpRadarX") is 37.5f && Read(Current(), "PvpRadarY") is 61.25f,
                    "resetting the palette saves once and leaves layout and position unchanged");
            }
            try { TestRadarAppearance(); }
            finally
            {
                Set("<Preferences>k__BackingField", prefs);
                io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
            }
            void TestRetreatHighlights()
            {
                const uint green = 0xFF84FF45;
                var retreatOptions = cfg.GetType().GetMethod("Copy", B)!.Invoke(cfg, null)!;
                Write(retreatOptions, "PvpPredictGuard", false);
                Write(retreatOptions, "PvpRadarSize", 150);
                Write(retreatOptions, "PvpRadarX", 50f);
                Write(retreatOptions, "PvpRadarY", 50f);
                Write(retreatOptions, "PvpRadarAngle", 0f);
                var saves = 0;
                Set("<Preferences>k__BackingField", prefs.GetType().GetConstructors(B).Single()
                    .Invoke([retreatOptions, (Action<object>)(_ => ++saves)]));
                var layoutType = kit.GetType("LocalToolkit.PvpRadarLayout", true)!;
                var create = layoutType.GetMethod("Create", fields)!;
                var origin = layoutType.GetMethod("Origin", B)!;
                var styleType = kit.GetType("LocalToolkit.RadarStyle", true)!;
                var previewField = panel.GetField("radarPreview", fields)!;
                var scene = panel.GetField("radarScene", fields)!;
                var priorScene = scene.GetValue(null);
                var priorPreview = previewField.GetValue(null);
                Check(panel.GetField("radarSceneNames", fields)!.GetValue(null) is string[] scenes &&
                    scenes.Length > 3 && scenes[3].Contains("撤退"), "retreat preview is selectable");

                // Separate the actual green strip in the info column from the green
                // chevrons on the dial. A text-only warning must never imply a bearing.
                void Render(string label, bool strip, bool arrows, int? sample = null)
                {
                    if (sample is int index)
                    {
                        Page("PvpRadarLayout");
                        scene.SetValue(null, index);
                        previewField.SetValue(null, true);
                    }
                    ImGui.NewFrame();
                    try
                    {
                        var viewport = ImGui.GetMainViewport();
                        var em = ImGui.GetFontSize();
                        object?[] args = [viewport.WorkPos, viewport.WorkSize, em, Read(retreatOptions, "PvpRadarSize"), true, true, false,
                            Read(retreatOptions, "PvpRetreat"), null, Read(retreatOptions, "PvpRadarStyle")];
                        Check(create.Invoke(null, args) is true, label + " layout");
                        var layout = args[8]!;
                        var start = (Vector2)origin.Invoke(layout, [50f, 50f])!;
                        var center = start + (Vector2)Read(layout, "Center")!;
                        var radius = (float)Read(layout, "Radius")!;
                        var info = start + new Vector2((float)Read(layout, "InfoX")!, (float)Read(layout, "InfoY")!);
                        var draw = ImGui.GetForegroundDrawList(viewport);
                        var first = draw.VtxBuffer.Size;
                        overlay.Invoke(null, [combat]);
                        var vertices = draw.VtxBuffer;
                        var greenCount = 0;
                        var dialCount = 0;
                        var dialOffset = Vector2.Zero;
                        float left = float.PositiveInfinity, right = float.NegativeInfinity;
                        for (var i = first; i < vertices.Size; i++)
                        {
                            if (vertices[i].Col != green) continue;
                            ++greenCount;
                            var p = vertices[i].Pos;
                            if (p.X >= info.X && p.Y >= info.Y)
                            {
                                left = MathF.Min(left, p.X);
                                right = MathF.Max(right, p.X);
                            }
                            else if (Vector2.Distance(p, center) <= radius + em)
                            {
                                ++dialCount;
                                dialOffset += p - center;
                            }
                        }
                        Check(vertices.Size > first && (strip ? right - left > 4 * em : greenCount == 0),
                            label + " retreat strip visibility");
                        Check(arrows ? dialCount >= 6 : dialCount == 0, label + " directional double arrow");
                        if (arrows && !sample.HasValue)
                        {
                            // The lone threat is east of us. The marker must point west in map space.
                            var radians = (float)Read(retreatOptions, "PvpRadarAngle")! * MathF.PI / 180;
                            var expected = new Vector2(-MathF.Cos(radians), MathF.Sin(radians));
                            Check(Vector2.Dot(Vector2.Normalize(dialOffset), expected) > .99f,
                                label + " points away from the enemy after radar rotation");
                        }
                    }
                    finally { ImGui.EndFrame(); }
                    if (sample.HasValue)
                        Check(Read(snapshot, "Active") is false && Read(snapshot, "Retreat") is false &&
                            Read(snapshot, "Enemies") is 0 && float.IsNaN((float)Read(snapshot, "SafeAngle")!),
                            label + " preview leaves the live snapshot untouched");
                }

                void Encounter(int hp, bool balanced)
                {
                    Observe("Begin", 30000L, 0f);
                    Observe("Add", 1u, 21u, 12f, 0f, 90, true, false, false, false, Type.Missing);
                    if (balanced) Observe("Add", 2u, 21u, -12f, 0f, 90, true, false, false, false, Type.Missing);
                    Observe("Complete", hp);
                }
                try
                {
                    foreach (var name in new[] { "Classic", "Side", "Compact" })
                    {
                        Write(retreatOptions, "PvpRadarStyle", Enum.Parse(styleType, name));
                        Write(retreatOptions, "PvpRetreat", true);
                        Observe("Reset");
                        for (var index = 0; index <= 3; ++index)
                            Render($"{name} preview {index}", index == 3, index == 3, index);
                        Write(retreatOptions, "PvpRetreat", false);
                        Render(name + " preview disabled", false, false, 3);
                        previewField.SetValue(null, false);
                        Encounter(30, false);
                        Check(Read(snapshot, "Retreat") is true && float.IsFinite((float)Read(snapshot, "SafeAngle")!),
                            name + " low HP and one-sided pressure provide a retreat direction");
                        Render(name + " retreat disabled", false, false);
                        Write(retreatOptions, "PvpRetreat", true);
                        Render(name + " retreat", true, true);
                        foreach (var (size, angle) in new[] { (50, 90f), (175, 137.5f), (250, 270f) })
                        {
                            Write(retreatOptions, "PvpRadarSize", size);
                            Write(retreatOptions, "PvpRadarAngle", angle);
                            Render($"{name} retreat at {size}% and {angle} degrees", true, true);
                        }
                        Write(retreatOptions, "PvpRadarSize", 150);
                        Write(retreatOptions, "PvpRadarAngle", 0f);
                        Encounter(30, true);
                        Check(Read(snapshot, "Retreat") is true && float.IsNaN((float)Read(snapshot, "SafeAngle")!),
                            name + " equal pressure cancels the direction but keeps the warning");
                        Render(name + " no reliable direction", true, false);
                        Encounter(100, false);
                        Render(name + " safe", false, false);
                    }
                    Check(saves == 0, "retreat samples and live HUD rendering do not save preferences");
                }
                finally
                {
                    previewField.SetValue(null, priorPreview);
                    scene.SetValue(null, priorScene);
                    Set("<Preferences>k__BackingField", prefs);
                }
            }
            TestRetreatHighlights();
            cfg.GetType().GetProperty("PvpTacticalHud")!.SetValue(cfg, false);
            Check(Vertices() == 0, "Tactical HUD off leaves no overlay");
            foreach (var flag in hudFlags) cfg.GetType().GetProperty(flag)!.SetValue(cfg, false);
            Observe("Reset");
            var all = Page("PvpAllSkills");
            Check(Read(cfg, "PvpSealRockStableIcon") is true &&
                Page("PvpSealRockStableIcon").Contains("稳定尘封秘岩单体键图标"),
                "Seal Rock icon filter is searchable and independent of the job preview");
            Check(Read(cfg, "PvpAllSkills") is true && all.Contains("全职业自动技能") && all.Contains("卫护队友") &&
                all.Contains("自动循环优先") && !all.Contains("请在 WrathCombo"),
                "all-job search opens the default mode with target support and input priority explained");
            var preview = Page("PvpSummonerComet");
            var quick = Draw("PvP quick panel", 320, () => panel.GetMethod("DrawPvpQuick", fields)!.Invoke(null, [combat]));
            Check(preview.Contains("自动施放彗星") && !preview.Contains("自动列阵") &&
                quick.Contains("骑士") && quick.Contains("自动列阵") && !quick.Contains("彗星") &&
                quick.Contains("离线循环状态"), "quick panel follows the active job during a different job preview");
            var warrior = Page("PvpWarriorLimit");
            Check(((uint[])panel.GetField("PvpJobs", fields)!.GetValue(null)!).Contains(21u) &&
                warrior.Contains("原初的怒号") && warrior.Contains("无法使用防御") && warrior.Contains("可自动使用猛攻和蛮荒崩裂") &&
                warrior.Contains("全力挥打") && !warrior.Contains("自动列阵"),
                "warrior search opens its job options and explains guard lockout, automatic movement and knockback");
            var pull = Page("PvpWarriorFrontlinePull");
            Check(pull.Contains("纷争前线主动献身") && pull.Contains("5 米外、15 米内") &&
                pull.Contains("可能主动开战") && !quick.Contains("主动献身"),
                "frontline pull search opens the warrior page without changing the active paladin panel");
            row = Activator.CreateInstance(job, [null, 21u, null]);
            var paladin = Page("PvpPaladinLimit");
            var warriorQuick = Draw("Warrior quick panel", 285, () => panel.GetMethod("DrawPvpQuick", fields)!.Invoke(null, [combat]));
            Check(Read(cfg, "PvpWarriorLimit") is true && paladin.Contains("自动列阵") && !paladin.Contains("原初的怒号") &&
                warriorQuick.Contains("战士") && warriorQuick.Contains("原初的怒号") && warriorQuick.Contains("15 秒") &&
                warriorQuick.Contains("全职业自动技能") && warriorQuick.Contains("可自动位移") &&
                !warriorQuick.Contains("自动列阵"), "warrior quick panel keeps its own default limit switch during a paladin preview");
            Check(writes == 0 && ReferenceEquals(Read(prefs, "Current"), cfg) &&
                Read(combat, "RotationEnabled") is false && Read(combat, "QuickOpen") is false,
                "drawing PvP panels leaves settings, rotation and window switches unchanged");
            var options = panel.GetMethod("DrawPvpJobOptions", fields)!;
            var allSkills = panel.GetMethod("DrawPvpAllSkills", fields)!;
            var filters = panel.GetMethod("DrawPvpGuardFilters", fields)!;
            void ClickOption(bool small, bool label, int row = 0, bool global = false, bool guard = false)
            {
                System.Numerics.Vector2 at = default;
                void Frame() => Draw("PvP setting", small ? 285 : 460, () =>
                {
                    at = ImGui.GetCursorScreenPos() + new System.Numerics.Vector2(
                        ImGui.GetFontSize() * (label ? 3.8f : 1), ImGui.GetFrameHeight() * .5f);
                    at.Y += row * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y);
                    if (guard) filters.Invoke(null, [prefs]);
                    else if (global) allSkills.Invoke(null, [prefs, small]);
                    else options.Invoke(null, [prefs, 21u, small, null]);
                });
                Frame();
                io.AddMousePosEvent(at.X, at.Y); Frame();
                io.AddMouseButtonEvent(0, true); Frame();
                io.AddMouseButtonEvent(0, false); Frame(); Frame();
            }
            ClickOption(true, false);
            Check(writes == 1 && Read(Read(prefs, "Current")!, "PvpWarriorLimit") is false &&
                !Page("PvpWarriorLimit").Contains("无法使用防御"), "one quick toggle click updates the main job page once");
            ClickOption(false, true);
            Check(writes == 2 && Read(Read(prefs, "Current")!, "PvpWarriorLimit") is true &&
                Read(combat, "RotationEnabled") is false, "main option label restores the shared setting without enabling combat");
            ClickOption(true, false, row: 1);
            Check(writes == 3 && Read(Read(prefs, "Current")!, "PvpWarriorFrontlinePull") is false &&
                Read(Read(prefs, "Current")!, "PvpWarriorLimit") is true && warriorQuick.Contains("纷争前线主动献身") &&
                !Page("PvpWarriorFrontlinePull").Contains("可能主动开战"),
                "quick pull switch updates the main panel without changing the warrior limit option");
            ClickOption(false, true, row: 1);
            Check(writes == 4 && Read(Read(prefs, "Current")!, "PvpWarriorFrontlinePull") is true &&
                Read(combat, "RotationEnabled") is false, "restoring frontline pull leaves the session switch off");
            ClickOption(true, false, global: true);
            var dedicated = Page("PvpWarriorFrontlinePull");
            Check(writes == 5 && Read(Read(prefs, "Current")!, "PvpAllSkills") is false &&
                Read(Read(prefs, "Current")!, "PvpWarriorFrontlinePull") is true &&
                dedicated.Contains("职业专用模式") && dedicated.Contains("猛攻和蛮荒崩裂保留手动") &&
                !dedicated.Contains("自动循环优先"), "quick mode toggle preserves job preferences and restores manual movement");
            ClickOption(false, true, global: true);
            Check(writes == 6 && Read(Read(prefs, "Current")!, "PvpAllSkills") is true &&
                Read(combat, "RotationEnabled") is false && Page("PvpWarriorLimit").Contains("可自动使用猛攻"),
                "main label restores all-job mode without activating the rotation");
            ClickOption(false, false, guard: true);
            var withoutFilter = Read(prefs, "Current")!;
            ClickOption(false, true, row: 1, guard: true);
            var manualOnly = Read(prefs, "Current")!;
            var guardReload = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(manualOnly), cfg.GetType())!;
            Check(writes == 8 && Read(withoutFilter, "PvpManualGuard") is false &&
                Read(manualOnly, "PvpManualGuard") is true && Read(guardReload, "PvpManualGuard") is true &&
                Read(guardReload, "PvpAvoidGuarded") is false && Read(guardReload, "PvpTargeting") is false &&
                Read(guardReload, "PvpAutoGuard") is false && Read(combat, "RotationEnabled") is false,
                "manual guard click saves a separate copy and survives reload with automatic features off");
            ClickOption(false, false, row: 1, guard: true);
            Check(writes == 9 && Read(Read(prefs, "Current")!, "PvpManualGuard") is false &&
                Read(Read(prefs, "Current")!, "PvpAvoidGuarded") is false && Read(manualOnly, "PvpManualGuard") is true,
                "turning off manual guard leaves the automatic filter and preceding snapshot unchanged");
            ClickOption(false, true, row: 2, guard: true);
            var burstOff = Read(prefs, "Current")!;
            var burstReload = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(burstOff), cfg.GetType())!;
            Check(writes == 10 && Read(manualOnly, "PvpBurstAfterGuard") is true &&
                Read(burstReload, "PvpBurstAfterGuard") is false && Read(burstReload, "PvpAvoidGuarded") is false &&
                Read(burstReload, "PvpManualGuard") is false && Read(combat, "RotationEnabled") is false,
                "disabling burst after guard persists without changing other guard options or the rotation");
            ClickOption(false, false, row: 2, guard: true);
            var burstOn = Read(prefs, "Current")!;
            Check(writes == 11 && Read(burstOn, "PvpBurstAfterGuard") is true &&
                Read(burstOn, "PvpAvoidGuarded") is false && Read(burstOn, "PvpManualGuard") is false &&
                Read(burstOff, "PvpBurstAfterGuard") is false,
                "burst after guard can be enabled independently and does not mutate prior snapshots");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
            foreach (var (field, value) in saved) field.SetValue(null, value);
        }
    }
}
