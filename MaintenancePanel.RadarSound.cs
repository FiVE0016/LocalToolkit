using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static readonly string[] RadarSoundNames = Enumerable.Range(1, Configuration.RadarSoundCount)
        .Select(id => $"<se.{id}>").ToArray();

    private static void DrawRadarSoundPicker(PvpCombatModule combat)
    {
        var preferences = combat.Preferences;
        var selected = preferences.Current.PvpRadarSoundId;
        ImGui.SetNextItemWidth(MathF.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 8));
        if (ImGui.BeginCombo("雷达提示音", RadarSoundNames[selected - 1]))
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
            if (choice != selected)
            {
                try
                {
                    preferences.Update(next => next.PvpRadarSoundId = choice);
                    radarTestError = null;
                }
                catch (Exception error)
                {
                    radarTestError = $"提示音保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
                }
            }
        }
        const string listen = "试听提示音";
        ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize(listen).X + 2 * ImGui.GetStyle().FramePadding.X);
        if (ImGui.Button(listen))
            radarTestError = combat.TryRadarSound() ? null : "当前无法试听，请登录角色后重试。";
        if (radarTestError != null) ImGui.TextWrapped(radarTestError);
    }
}
