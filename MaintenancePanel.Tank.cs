using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static partial class MaintenancePanel
{
    private static (string Label, float Seconds)? tankEdit;
    private static string? tankSaveError;
    private static int? busterThresholdDraft;
    private static string? guardSaveError;

    private static void DrawTankHealing(TankHealManager? manager)
    {
        if (manager == null) { ImGui.TextWrapped("坦克治疗协调未加载。"); return; }
        var prefs = manager.Preferences;
        DrawCombatOption(prefs, null, ToolboxHelp.TankHealing, "按无敌剩余时间恢复自动单体治疗",
            c => c.TankHealTiming, (c, v) => c.TankHealTiming = v, ref tankSaveError);
        var current = prefs.Current;
        if (!current.TankHealTiming) return;
        ImGui.TextWrapped("倒计时进入指定秒数后重新参与选人。0 秒表示等状态结束。手动治疗和群疗照常。");
        void Save(Action<Configuration> edit)
        {
            try { prefs.Update(edit); tankSaveError = null; }
            catch (Exception error) { tankSaveError = $"设置未保存。{DiagnosticPrivacy.Error(error)}"; }
        }
        void Slider(string label, int tenths, Action<Configuration, int> set)
        {
            var value = tankEdit is { } edit && edit.Label == label ? edit.Seconds : Math.Clamp(tenths, 0, 100) / 10f;
            ImGui.SetNextItemWidth(Math.Clamp(ImGui.GetContentRegionAvail().X - 11 * ImGui.GetFontSize(),
                ImGui.GetFontSize() * 6, ImGui.GetFontSize() * 17));
            ImGui.SliderFloat(label, ref value, 0f, 10f, "%.1f 秒", ImGuiSliderFlags.AlwaysClamp);
            if (ImGui.IsItemActive()) tankEdit = (label, value);
            else if (tankEdit?.Label == label) tankEdit = null;
            if (!ImGui.IsItemDeactivatedAfterEdit() || !float.IsFinite(value)) return;
            var next = Math.Clamp((int)MathF.Round(value * 10), 0, 100);
            if (next != tenths) Save(c => set(c, next));
        }

        Slider("战士 · 死斗", current.HolmgangHealTenths, (c, v) => c.HolmgangHealTenths = v);
        Slider("绝枪 · 超火流星", current.SuperbolideHealTenths, (c, v) => c.SuperbolideHealTenths = v);
        Slider("暗骑 · 行尸走肉", current.LivingDeadHealTenths, (c, v) => c.LivingDeadHealTenths = v);
        Slider("暗骑 · 死而不僵", current.WalkingDeadHealTenths, (c, v) => c.WalkingDeadHealTenths = v);
        Slider("暗骑 · 出死入生", current.RebirthHealTenths, (c, v) => c.RebirthHealTenths = v);
        var rescue = current.WalkingDeadRescue;
        if (ToolboxUi.Toggle("死而不僵期间提前救援", ref rescue)) Save(c => c.WalkingDeadRescue = rescue);
        if (rescue) ImGui.TextWrapped("死而不僵剩余 6 秒内且体力不超过 25%，或剩余 2.5 秒内仍未解除时，提前允许治疗。");
        if (ImGui.SmallButton("恢复默认时机"))
        {
            tankEdit = null;
            Save(c =>
            {
                c.HolmgangHealTenths = c.RebirthHealTenths = c.SuperbolideHealTenths = 25;
                c.LivingDeadHealTenths = 0;
                c.WalkingDeadHealTenths = 40;
                c.WalkingDeadRescue = true;
            });
        }
        ImGui.TextWrapped(manager.Wrath.Status);
        ImGui.TextWrapped(manager.Boss.Status);
    }

    private static void DrawLethalGuard(WrathTankTargetAdapter? adapter)
    {
        if (adapter == null) { ImGui.TextWrapped("致死保护未加载。"); return; }
        var prefs = adapter.TankHealing.Preferences;
        DrawCombatOption(prefs, null, ToolboxHelp.LethalGuard, "预计下一击致死时自动开无敌",
            c => c.LethalInvulnerability, (c, v) => c.LethalInvulnerability = v, ref guardSaveError);
        if (!prefs.Current.LethalInvulnerability) return;
        ImGui.TextWrapped("四坦 PvE 生效。按本场同一敌人的同一技能或规律普攻估算。当前体力加护盾能承受时不触发。");
        ImGui.TextWrapped("不会打断施法或抢占技能队列。未见过的攻击、突发伤害、无敌无效机制可能无法保护。");
        void Save(Action<Configuration> edit)
        {
            try { prefs.Update(edit); guardSaveError = null; }
            catch (Exception error) { guardSaveError = $"设置未保存。{DiagnosticPrivacy.Error(error)}"; }
        }
        var fallback = prefs.Current.UnknownTankbusterFallback;
        if (ToolboxUi.Toggle("无样本时也防单次死刑", ref fallback))
            Save(c => c.UnknownTankbusterFallback = fallback);
        var threshold = busterThresholdDraft ?? prefs.Current.UnknownTankbusterThreshold;
        ImGui.SetNextItemWidth(Math.Clamp(ImGui.GetContentRegionAvail().X - 9 * ImGui.GetFontSize(),
            ImGui.GetFontSize() * 6, ImGui.GetFontSize() * 17));
        ImGui.SliderInt("死刑保底阈值", ref threshold, 1, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
        busterThresholdDraft = ImGui.IsItemActive() ? threshold : null;
        if (ImGui.IsItemDeactivatedAfterEdit() && threshold != prefs.Current.UnknownTankbusterThreshold)
            Save(c => c.UnknownTankbusterThreshold = threshold);
        var reset = $"恢复 {Configuration.DefaultTankbusterThreshold}%";
        ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize(reset).X + 2 * ImGui.GetStyle().FramePadding.X);
        if (ImGui.SmallButton(reset) && prefs.Current.UnknownTankbusterThreshold != Configuration.DefaultTankbusterThreshold)
            Save(c => c.UnknownTankbusterThreshold = Configuration.DefaultTankbusterThreshold);
        if (!prefs.Current.UnknownTankbusterFallback)
            ImGui.TextWrapped("保底已关闭。可先保存阈值，开启后生效。");
        ImGui.TextWrapped("没有伤害样本时，只有 BossMod 预报你即将承受单次死刑，且当前体力加护盾不超过设定比例，才尝试开无敌。阈值越高，越容易提前消耗无敌。");
        ImGui.TextWrapped(adapter.Emergency.Status);
        if (adapter.Emergency.LastDecision is { } last) ImGui.TextWrapped(last);
    }
}
