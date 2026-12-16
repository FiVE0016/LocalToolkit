using System.Reflection;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;

internal static unsafe partial class Program
{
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
            Check(Page("PvpAvoidGuarded").Contains("跳过防御中的敌人") && Read(cfg, "PvpAvoidGuarded") is false &&
                Read(cfg, "PvpPredictGuard") is false && writes == 0,
                "opening the tactics page preserves disabled guarded target filtering and defensive settings");
            Write(cfg, "PvpAvoidGuarded", true);
            var snapshot = Activator.CreateInstance(kit.GetType("LocalToolkit.PvpAwareness", true)!, true)!;
            Set("<Awareness>k__BackingField", snapshot);
            void Observe(string method, params object[] args) =>
                snapshot.GetType().GetMethod(method, B)!.Invoke(snapshot, args);
            var overlay = panel.GetMethod("DrawTacticalHud", fields)!;
            int Vertices()
            {
                ImGui.NewFrame();
                try
                {
                    var fg = ImGui.GetForegroundDrawList(ImGui.GetMainViewport());
                    var before = fg.VtxBuffer.Size;
                    var active = ImGui.IsAnyItemActive();
                    overlay.Invoke(null, [combat]);
                    Check(ImGui.IsAnyItemActive() == active, "Tactical HUD does not take interaction");
                    return fg.VtxBuffer.Size - before;
                }
                finally { ImGui.EndFrame(); }
            }
            string[] hudFlags = ["PvpTacticalHud", "PvpRadar", "PvpEnemyWatch", "PvpPredictGuard", "PvpRetreat"];
            foreach (var flag in hudFlags) cfg.GetType().GetProperty(flag)!.SetValue(cfg, true);
            Check(Read(cfg, "PvpRadarLocked") is true && Read(cfg, "PvpRadarSize") is 100 &&
                Read(cfg, "PvpRadarSound") is false && Read(cfg, "PvpRadarFollowCamera") is false,
                "radar defaults to locked, original scale, fixed orientation and no sound");
            Check(Read(cfg, "PvpRadarSoundId") is 1, "radar keeps the original sound by default");
            for (var id = 1; id <= 16; id++)
            {
                Write(cfg, "PvpRadarSoundId", id);
                Check(Read(cfg, "PvpRadarSoundId") is int stored && stored == id,
                    $"radar accepts game sound {id}");
            }
            foreach (var invalid in new[] { int.MinValue, -1, 0, 17, int.MaxValue })
            {
                Write(cfg, "PvpRadarSoundId", 16);
                Write(cfg, "PvpRadarSoundId", invalid);
                Check(Read(cfg, "PvpRadarSoundId") is 1, $"invalid radar sound {invalid} falls back to sound 1");
            }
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
                Observe("Add", i, 21u, 3f, 5f * i, 85, true, true, false, false);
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
                void PickerFrame() => Draw("Radar sound selection", 380, () =>
                {
                    pickerPos = ImGui.GetCursorScreenPos() + new Vector2(20, ImGui.GetFrameHeight() * .5f);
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
                    Read(chosen, "PvpRadarSound") is false && Read(chosen, "PvpRadarLocked") is true &&
                    Read(chosen, "PvpRadarX") is float x && x > 100 && Read(chosen, "PvpRadarY") is float y && y > 100,
                    "selecting sound 3 saves once without changing alerts, lock or offscreen position");

                var rangeGetter = chosen.GetType().GetMethod("RadarRangeFor", B)!;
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
                        Check(RangeOf(copy, id) == Math.Clamp(JobDefault(id) + shift, 1, 100),
                            $"job {id} applies global offset {shift} within the visible range");
                }
                Write(copy, rangeOffset, 3);
                Check(RangeOf(copy, 21, 11) == 14, "global offset uses the live skill table when available");
                SetRange(copy, 21, 11, 11);
                SetRange(copy, 31, 28, 25);
                Write(copy, rangeOffset, -2);
                Check(RangeOf(copy, 21, 12) == 11 && RangeOf(copy, 31, 25) == 28 && RangeOf(copy, 38) == 13,
                    "explicit values equal to the base or shifted range stay pinned when the offset changes");
                SetRange(copy, 21, 0, 12);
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
                row = Activator.CreateInstance(job, [null, 38u, null]);
                Page("PvpRadarRange");
                Check(Display(false) == 18 && Display(true) == 18,
                    "switching from a pinned job to Dancer applies its default plus the global offset");
                Write(chosen, rangeOffset, -2);
                Check(Display(false) == 13, "the current job tracks subsequent global changes");
                row = Activator.CreateInstance(job, [null, 19u, null]);
                Page("PvpRadarRange");
                Check(Display(false) == 1 && radarWrites == 4 && Read(chosen, "PvpRadarSoundId") is 3 &&
                    Read(chosen, "PvpRadarSound") is false && Read(chosen, "PvpRadarLocked") is true,
                    "job changes preserve the other job ranges, sound choice and layout without writing");
            }
            finally
            {
                Set("<Preferences>k__BackingField", prefs);
                io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
            }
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
            void ClickOption(bool small, bool label, bool second = false, bool global = false)
            {
                System.Numerics.Vector2 at = default;
                void Frame() => Draw("PvP setting", small ? 285 : 460, () =>
                {
                    at = ImGui.GetCursorScreenPos() + new System.Numerics.Vector2(
                        ImGui.GetFontSize() * (label ? 3.8f : 1), ImGui.GetFrameHeight() * .5f);
                    if (second) at.Y += ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y;
                    if (global) allSkills.Invoke(null, [prefs, small]);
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
            ClickOption(true, false, second: true);
            Check(writes == 3 && Read(Read(prefs, "Current")!, "PvpWarriorFrontlinePull") is false &&
                Read(Read(prefs, "Current")!, "PvpWarriorLimit") is true && warriorQuick.Contains("纷争前线主动献身") &&
                !Page("PvpWarriorFrontlinePull").Contains("可能主动开战"),
                "quick pull switch updates the main panel without changing the warrior limit option");
            ClickOption(false, true, second: true);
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
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
            foreach (var (field, value) in saved) field.SetValue(null, value);
        }
    }
}
