using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    private static void TestRaiseManagement()
    {
        var policy = kit.GetType("LocalToolkit.RaisePolicy", true)!;
        var row = kit.GetType("LocalToolkit.RaiseSetting", true)!;
        var type = kit.GetType("LocalToolkit.Configuration", true)!;
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        object? Call(string name, params object[] args) => policy.GetMethod(name, flags)!.Invoke(null, args);
        object ReadConfig(string json) => JsonConvert.DeserializeObject(json, type)!;
        object Reload(object c) => ReadConfig(JsonConvert.SerializeObject(c));
        object Setting(string id, string plugin, string jobs, string value, string option = "复活功能") =>
            Activator.CreateInstance(row, id, plugin, option, jobs, value)!;
        IDictionary Saved(object c) => (IDictionary)Read(c, "RaiseSettings")!;
        bool Observe(object c, params object[] options)
        {
            var arr = Array.CreateInstance(row, options.Length);
            for (var i = 0; i < options.Length; ++i) arr.SetValue(options[i], i);
            return Call("Observe", Saved(c), arr) is true;
        }
        bool Exception(object c, string key) => Read(Saved(c)[key]!, "Previous") != null;
        const string heal = "Wrath.Healer", caster = "Wrath.Caster", req = "Wrath.Require";
        const string boss = "Boss.Healer.A", other = "Boss.Healer.B";
        const string allHealers = "白魔、学者、占星、贤者";
        var old = ReadConfig("""{"ReserveRaiseSwiftcast":true,"AllianceRaise":true}""");
        Check(Call("Preference", old) is false && Call("ReserveWrath", old) is true &&
            Call("Preference", ReadConfig("{}")) == null, "migrate only previously enabled reserve mode");
        var h = Setting(heal, "WrathCombo", allHealers, "关闭");
        var c = Setting(caster, "WrathCombo", "召唤、赤魔、青魔", "关闭");
        var r = Setting(req, "WrathCombo", "全职业", "关闭");
        var a = Setting(boss, "BossMod", allHealers, "仅即刻", "A · 治疗复活");
        var b = Setting(other, "BossMod", allHealers, "不用即刻", "B · 治疗复活");
        Check(Observe(old, h, c, r, a, b) && !Exception(old, heal) && !Exception(old, boss) &&
            !Observe(old, b, a, c, h, r), "baseline ignores ordering and original option differences");
        var cfg = type.GetMethod("Copy", B)!.Invoke(old, null)!;
        Write(cfg, "ManageRaiseSwiftcast", true);
        Write(cfg, "ReserveRaiseSwiftcast", false);
        Check(Call("Preference", cfg) is true && !Observe(cfg, h, c, r, a, b),
            "policy switches never become external edits");
        var h2 = Setting(heal, "WrathCombo", allHealers, "开启");
        var a2 = Setting(boss, "BossMod", allHealers, "关闭", "A · 治疗复活");
        Check(Observe(cfg, h2, a2) && Exception(cfg, heal) && Exception(cfg, boss) &&
            !Exception(cfg, other) && !Exception(cfg, caster) && !Exception(old, heal) &&
            Read(Saved(cfg)[heal]!, "Previous") is "关闭" && Read(Saved(cfg)[heal]!, "Jobs") is allHealers,
            "external role and preset edits are isolated and carry job, option and previous value");
        cfg = Reload(cfg);
        Write(cfg, "ReserveRaiseSwiftcast", true);
        Check(!Observe(cfg) && !Observe(cfg, c, r, b) && Exception(cfg, heal) && Exception(cfg, boss) &&
            Call("ReserveWrath", cfg) is true, "unload, preset switch and restart keep manual key changes local");
        Check(Observe(cfg, h) && Exception(cfg, heal) && Read(Saved(cfg)[heal]!, "Previous") is "开启",
            "a second external edit remains independent even if it now matches the global preference");
        Call("Follow", cfg, heal);
        Check(!Exception(cfg, heal) && Exception(cfg, boss) && !Observe(cfg, h) && Exception(Reload(cfg), boss),
            "restore a single setting without editing the original, or clearing other exceptions");
        var r2 = Setting(req, "WrathCombo", "全职业", "开启");
        Check(Observe(cfg, r2) && Call("ReserveWrath", cfg) is false && Call("Preference", cfg) is false,
            "honor externally required Swiftcast without overriding the toolbox or manual buttons");
        Check(Observe(cfg, r) && Call("ReserveWrath", cfg) is true && Exception(cfg, req),
            "removing the instant-only requirement permits casting without forcing Swiftcast");
        Write(cfg, "ManageRaiseSwiftcast", false);
        Check(Call("Preference", cfg) == null && Call("ReserveWrath", cfg) is false &&
            Exception(Reload(cfg), req), "pause restores native handling without discarding adjustments");
        Write(cfg, "ManageRaiseSwiftcast", true);
        Check(Observe(cfg, r2) && Call("ReserveWrath", cfg) is false, "external edit while paused is detected on resume");
        Call("Follow", cfg, req);
        Check(Call("ReserveWrath", cfg) is true && !Exception(cfg, req) && !Observe(cfg, r2),
            "resetting the requirement exception resumes reserve policy without altering the source");

        var writes = 0;
        var prefs = kit.GetType("LocalToolkit.ToolboxPreferences", true)!.GetConstructors(B).Single()
            .Invoke([cfg, (Action<object>)(_ => writes++)]);
        var manager = kit.GetType("LocalToolkit.RaiseCoordinator", true)!.GetConstructors(B).Single()
            .Invoke([null, null, prefs]);
        var adapter = RuntimeHelpers.GetUninitializedObject(kit.GetType("LocalToolkit.WrathTankTargetAdapter", true)!);
        adapter.GetType().GetField("preferences", B)!.SetValue(adapter, prefs);
        adapter.GetType().GetField("<Raises>k__BackingField", B)!.SetValue(adapter, manager);
        var draw = kit.GetType("LocalToolkit.MaintenancePanel", true)!.GetMethod("DrawRaiseManagement", flags)!;
        foreach (var width in new[] { 290f, 850f })
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowSize(new(width, 800));
            ImGui.Begin("Raise management test");
            try { draw.Invoke(null, [adapter]); }
            finally { ImGui.End(); ImGui.EndFrame(); }
        }
        Check(writes == 0, "narrow and wide panels render existing exceptions without changing settings");
        manager.GetType().GetMethod("SetMode", B)!.Invoke(manager, [true]);
        var current = Read(manager, "Config")!;
        Check(Call("Preference", current) is true && Exception(current, boss),
            "management command changes preference while keeping BossMod overrides");
        manager.GetType().GetMethod("Follow", B)!.Invoke(manager, [boss]);
        Check(writes == 2 && !Exception(Read(manager, "Config")!, boss) && Exception(current, boss),
            "restore-one command updates an independent settings copy");
        ((IDisposable)manager).Dispose();
    }
}
