using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static readonly string[] RadarSoundNames = Enumerable.Range(1, Configuration.RadarSoundCount)
        .Select(id => $"<se.{id}>").ToArray();

    private static void DrawRadarSoundPicker(PvpCombatModule combat)
    {
        var preferences = combat.Preferences;
        var c = preferences.Current;
        void Save(Action<Configuration> edit)
        {
            try { preferences.Update(edit); radarTestError = null; }
            catch (Exception error)
            {
                radarTestError = $"提示音保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
            }
        }

        void Picker(string label, int selected, bool enabled, Action<Configuration, int> choose,
            Action<Configuration, bool> toggle)
        {
            ImGui.PushID(label);
            try
            {
                ImGui.SetNextItemWidth(MathF.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 7));
                if (ImGui.BeginCombo(label, RadarSoundNames[selected - 1]))
                {
                    var choice = selected;
                    try
                    {
                        for (var id = 1; id <= RadarSoundNames.Length; id++)
                        {
                            if (ImGui.Selectable(RadarSoundNames[id - 1], id == selected)) choice = id;
                            if (id == selected) ImGui.SetItemDefaultFocus();
                        }
                    }
                    finally { ImGui.EndCombo(); }
                    if (choice != selected) Save(n => choose(n, choice));
                }
                ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize("试听").X + 2 * ImGui.GetStyle().FramePadding.X);
                if (ImGui.SmallButton("试听"))
                    radarTestError = combat.TryRadarSound(selected) ? null : "当前无法试听，请登录角色后重试。";
                ToolboxHelp.SameLineIfFits(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("启用").X);
                if (ImGui.Checkbox("启用", ref enabled)) Save(n => toggle(n, enabled));
            }
            finally { ImGui.PopID(); }
        }

        Picker("进入射程", c.PvpRadarSoundId, c.PvpRadarEnterSound,
            static (n, id) => n.PvpRadarSoundId = id, static (n, on) => n.PvpRadarEnterSound = on);
        Picker("退出射程", c.PvpRadarExitSoundId, c.PvpRadarExitSound,
            static (n, id) => n.PvpRadarExitSoundId = id, static (n, on) => n.PvpRadarExitSound = on);
        Picker("圈内每秒", c.PvpRadarStaySoundId, c.PvpRadarStaySound,
            static (n, id) => n.PvpRadarStaySoundId = id, static (n, on) => n.PvpRadarStaySound = on);
        var independent = c.PvpRadarIndependentSounds;
        if (ToolboxUi.Toggle("三种音效相互独立（不设优先级）", ref independent))
            Save(n => n.PvpRadarIndependentSounds = independent);
        var visible = c.PvpRadarSoundVisibleOnly;
        if (ToolboxUi.Toggle("仅提醒可选中且视线可达的敌人", ref visible))
            Save(n => n.PvpRadarSoundVisibleOnly = visible);
        ImGui.TextWrapped(independent
            ? "独立模式下，每批敌人进出都可提示，圈内每秒提示照常。三种音效可以同时响。"
            : preferences.Current.PvpRadarStaySound
                ? "优先模式下，首人进入时提示一次。圈内持续有人时只响每秒提示，中途增减人数不响。最后一人离开时提示退出。"
                : "圈内每秒提示已关闭。优先模式下，每批敌人进出都可提示，同时进出时优先播放进入音效。");
        if (radarTestError != null) ImGui.TextWrapped(radarTestError);
    }
}
