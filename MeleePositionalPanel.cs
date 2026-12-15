using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal static class MeleePositionalPanel
{
    private static readonly string[] Jobs = ["武僧", "龙骑士", "忍者", "武士", "钐镰客", "蝰蛇剑士"];
    private static readonly string[] LeadOptions = ["提前 1 个 GCD", "提前 2 个 GCD", "提前 3 个 GCD"];
    private static readonly string[] BufferOptions = ["0 米", "0.5 米", "1.5 米", "3 米"];
    private static string? saveError;

    internal static void Draw(MeleePositionalModule? module)
    {
        if (module == null)
        {
            ImGui.TextWrapped("近战自动身位未加载，请查看卫月日志。");
            ToolboxHelp.Inline(ToolboxHelp.MeleePositionals);
            return;
        }

        var config = module.Preferences.Current;
        var enabled = config.MeleePositionals;
        var solo = config.MeleePositionalSolo;
        var includeCleared = config.MeleePositionalIncludeCleared;
        var inDuty = config.MeleePositionalsInAutoDuty;
        var lead = Math.Clamp(config.MeleePositionalLead, 1, LeadOptions.Length) - 1;
        var buffer = Math.Clamp(config.MeleePositionalBuffer, 0, BufferOptions.Length - 1);
        var jobs = config.MeleePositionalJobs;
        var changed = ImGui.Checkbox("启用近战自动身位协调", ref enabled);
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionals);
        ImGui.TextWrapped("WrathCombo 负责技能，BossMod 负责移动。躲避机制和手动走位优先。");
        ImGui.PushTextWrapPos(0f);
        try { ImGui.TextUnformatted(module.Status); }
        finally { ImGui.PopTextWrapPos(); }
        ImGui.Spacing();
        changed |= ImGui.Checkbox("未选中目标时自动跟随唯一敌人的身位", ref solo);
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionalSolo);
        ImGui.Indent();
        ImGui.BeginDisabled(!solo);
        changed |= ImGui.Checkbox("手动取消的目标也参与身位判断", ref includeCleared);
        ImGui.EndDisabled();
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionalIncludeCleared);
        ImGui.Unindent();
        changed |= ImGui.Checkbox("AutoDuty 运行期间协调身位", ref inDuty);
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionalsInAutoDuty);
        changed |= Select("身位调整时机", LeadOptions, ref lead);
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionalLead);
        changed |= Select("身位边界余量", BufferOptions, ref buffer);
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionalBuffer);

        ImGui.TextUnformatted("适用职业");
        ToolboxHelp.Inline(ToolboxHelp.MeleePositionalJobs);
        for (var i = 0; i < Jobs.Length; i++)
        {
            if (i > 0)
                ToolboxHelp.SameLineIfFits(ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X +
                    ImGui.CalcTextSize(Jobs[i]).X);
            var mask = 1 << i;
            var selected = (jobs & mask) != 0;
            if (!ImGui.Checkbox(Jobs[i], ref selected)) continue;
            jobs = selected ? jobs | mask : jobs & ~mask;
            changed = true;
        }

        if (changed)
        {
            try
            {
                module.Preferences.Update(next =>
                {
                    next.MeleePositionals = enabled;
                    next.MeleePositionalSolo = solo;
                    next.MeleePositionalIncludeCleared = includeCleared;
                    next.MeleePositionalsInAutoDuty = inDuty;
                    next.MeleePositionalLead = lead + 1;
                    next.MeleePositionalBuffer = buffer;
                    next.MeleePositionalJobs = jobs;
                });
                saveError = null;
            }
            catch (Exception error)
            {
                saveError = $"近战身位设置保存失败，仍沿用原设置。{DiagnosticPrivacy.Error(error)}";
            }
        }
        if (saveError != null) ImGui.TextWrapped(saveError);
    }

    private static bool Select(string label, string[] options, ref int selected)
    {
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10);
        if (!ImGui.BeginCombo(label, options[selected])) return false;
        var original = selected;
        for (var i = 0; i < options.Length; i++)
            if (ImGui.Selectable(options[i], i == selected)) selected = i;
        ImGui.EndCombo();
        return selected != original;
    }
}
