using System.Reflection;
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
            f.Name.StartsWith("pvp", StringComparison.Ordinal)).ToDictionary(f => f, f => f.GetValue(null));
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
            Check(Page("PvpSealRockMount").Contains("改用随机坐骑") && Read(combat, "RotationEnabled") is false,
                "active mount preference exposes mount choices without enabling the rotation");
            cfg.GetType().GetProperty("PvpSealRockMount")!.SetValue(cfg, false);
            Check(Read(cfg, "PvpStartEnabled") is false && Page("PvpStartEnabled").Contains("登录或重载时开启 PvP 自动循环"),
                "startup preference is available and opt-in");
            cfg.GetType().GetProperty("PvpStartEnabled")!.SetValue(cfg, true);
            Check(Page("PvpStartEnabled").Contains("登录或重载时开启 PvP 自动循环") && Read(combat, "RotationEnabled") is false,
                "changing startup mode does not override a live pause");
            cfg.GetType().GetProperty("PvpStartEnabled")!.SetValue(cfg, false);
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
