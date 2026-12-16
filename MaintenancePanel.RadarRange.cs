using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static uint radarLastJob, radarEditJob;
    private static int? radarRangeDraft, radarOffsetDraft;
    private static bool radarConfirmReset;
    private static string? radarRangeError;

    // A different job may be previewed out of combat. The live map and sound
    // always follow the player, regardless of which job is being edited.
    private static int RadarDisplayRange(PvpCombatModule combat, bool preview)
    {
        var current = combat.CurrentJob;
        var editing = RadarOptionsVisible && radarLastJob == current;
        var selected = editing && radarEditJob != 0 ? radarEditJob : current;
        var shown = preview ? selected : current;
        if (editing && shown == selected && radarRangeDraft is { } draft) return draft;
        var cfg = combat.Preferences.Current;
        var basic = combat.RadarBasicRange(shown);
        if (editing && radarOffsetDraft is { } offset && !cfg.HasRadarRange(shown))
            return PvpRadarRange.Unified(shown, basic, offset);
        return cfg.RadarRangeFor(shown, basic);
    }

    private static void DrawRadarRange(PvpCombatModule combat, float width)
    {
        var current = combat.CurrentJob;
        if (current != radarLastJob)
        {
            radarLastJob = current;
            radarEditJob = 0;
            radarRangeDraft = null;
            radarRangeError = null;
            radarConfirmReset = false;
        }

        var prefs = combat.Preferences;
        void Save(Action<Configuration> change)
        {
            radarConfirmReset = false;
            try
            {
                prefs.Update(change);
                radarRangeError = null;
            }
            catch (Exception error)
            {
                radarRangeError = $"射程保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
            }
        }

        ToolboxUi.Section("职业雷达射程");
        var offset = radarOffsetDraft ?? prefs.Current.PvpRadarRangeOffset;
        ImGui.SetNextItemWidth(width);
        ImGui.SliderInt("统一增减", ref offset, PvpRadarRange.OffsetMin, PvpRadarRange.OffsetMax,
            "%+d 米", ImGuiSliderFlags.AlwaysClamp);
        radarOffsetDraft = ImGui.IsItemActive() ? offset : null;
        if (ImGui.IsItemDeactivatedAfterEdit() && offset != prefs.Current.PvpRadarRangeOffset)
            Save(next => next.PvpRadarRangeOffset = offset);
        ToolboxHelp.Inline(ToolboxHelp.PvpRadarRange);
        ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize("统一归零").X + 2 * ImGui.GetStyle().FramePadding.X);
        if (ImGui.Button("统一归零") && prefs.Current.PvpRadarRangeOffset != 0)
            Save(static next => next.PvpRadarRangeOffset = 0);
        ImGui.TextWrapped("统一增减以各职业基础射程为准，结果限于 1～100 米。开启独立设置后，该职业不再跟随。");

        var follow = $"跟随当前职业 · {PvpJobName(current)}";
        ImGui.SetNextItemWidth(MathF.Min(width, 16 * ImGui.GetFontSize()));
        if (ImGui.BeginCombo("射程职业", radarEditJob == 0 ? follow : PvpJobName(radarEditJob)))
        {
            var choice = radarEditJob;
            try
            {
                if (ImGui.Selectable(follow, radarEditJob == 0)) choice = 0;
                foreach (var id in PvpRadarRange.Jobs)
                    if (ImGui.Selectable(PvpJobName(id), radarEditJob == id)) choice = id == current ? 0 : id;
            }
            finally { ImGui.EndCombo(); }
            if (choice != radarEditJob)
            {
                radarEditJob = choice;
                radarRangeDraft = null;
                radarRangeError = null;
            }
        }
        var job = radarEditJob == 0 ? current : radarEditJob;
        if (!PvpRadarRange.Jobs.Contains(job))
        {
            ImGui.TextWrapped("请选择一个 PvP 职业设置射程。");
            return;
        }
        var basic = combat.RadarBasicRange(job);
        var normal = PvpRadarRange.Default(job, basic);

        // Keep the saved absolute value even when it equals the shared result.
        ImGui.PushID((int)job);
        try
        {
            var independent = prefs.Current.HasRadarRange(job);
            if (ToolboxUi.Toggle("独立设置", ref independent))
            {
                radarRangeDraft = null;
                Save(next => next.SetRadarRange(job, independent ? next.RadarRangeFor(job, basic) : 0));
                independent = prefs.Current.HasRadarRange(job);
            }
            var saved = prefs.Current.RadarRangeFor(job, basic);
            var value = independent ? radarRangeDraft ?? saved :
                PvpRadarRange.Unified(job, basic, radarOffsetDraft ?? prefs.Current.PvpRadarRangeOffset);
            ImGui.BeginDisabled(!independent);
            try
            {
                ImGui.SetNextItemWidth(width);
                ImGui.SliderInt("雷达射程", ref value, PvpRadarRange.Min, PvpRadarRange.Max,
                    "%d 米", ImGuiSliderFlags.AlwaysClamp);
                radarRangeDraft = independent && ImGui.IsItemActive() ? value : null;
                if (independent && ImGui.IsItemDeactivatedAfterEdit() && value != saved)
                    Save(next => next.SetRadarRange(job, value));
            }
            finally { ImGui.EndDisabled(); }
            ImGui.TextWrapped($"{PvpJobName(job)}  ·  基础 {normal} 米  ·  {(independent ? "独立" : "跟随统一")} {value} 米");
            if (ImGui.Button("恢复本职业默认射程")) Save(next => next.RestoreRadarRange(job, basic));
        }
        finally { ImGui.PopID(); }
        ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize("恢复全部默认").X + 2 * ImGui.GetStyle().FramePadding.X);
        if (ImGui.Button("恢复全部默认")) radarConfirmReset = true;
        if (radarConfirmReset)
        {
            ImGui.TextWrapped("将统一增减归零，并清除所有职业的独立射程。");
            if (ImGui.Button("确认重置全部射程")) Save(static next => next.ResetRadarRanges());
            ImGui.SameLine();
            if (ImGui.Button("取消##RadarReset")) radarConfirmReset = false;
        }
        if (radarRangeError != null) ImGui.TextWrapped(radarRangeError);
        ImGui.TextWrapped("只调整雷达内圈和提示音距离。实战跟随当前职业，技能实际射程不变。");
    }
}
