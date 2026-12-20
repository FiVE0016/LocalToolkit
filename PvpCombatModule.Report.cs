using Dalamud.Bindings.ImGui;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private sealed record MatchLine(string Name, int Attempts, int Confirmed, int Local, int Server,
        int Unknown, int Hits, long Damage);
    private sealed record MatchView(bool Finished, MatchLine[] Rows, string Gauge, string Elixir,
        string Rotation, bool Observing)
    {
        internal string Guard { get; init; } = "";
        internal bool Duel { get; init; }
    }
    private MatchView? previousView, currentView;

    // Snapshots share the report's refresh cadence. Do not parse translated
    // log lines, mix matches or inspect the live ledger while drawing.
    internal void DrawMatchReport()
    {
        var view = currentView ?? previousView;
        if (view == null) { ImGui.TextWrapped(MatchReport); return; }
        var rows = view.Rows;
        ToolboxUi.Section((view.Finished ? "上一场" : "本场") + (view.Duel ? "单挑" : "") + " · 自动操作");
        ImGui.TextWrapped($"尝试 {rows.Sum(x => x.Attempts)}　确认 {rows.Sum(x => x.Confirmed)}　拒绝 {rows.Sum(x => x.Local+x.Server)}　未确认 {rows.Sum(x => x.Unknown)}");
        ImGui.TextColored(ToolboxUi.Accent, $"命中 {rows.Sum(x => x.Hits)} 人次　伤害 {rows.Sum(x => x.Damage):N0}");
        ImGui.TextWrapped(view.Gauge);
        var wide = ImGui.GetContentRegionAvail().X >= 36 * ImGui.GetFontSize();
        if (ImGui.BeginTable(wide ? "##allHits" : "##hits", wide ? 8 : 5,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            try
            {
                void Column(string text, float width) => ImGui.TableSetupColumn(text, ImGuiTableColumnFlags.WidthStretch, width);
                Column("技能", 6);
                Column("尝试", 3);
                Column("确认", 3);
                if (wide) { Column("本地拒绝", 4.8f); Column("游戏拒绝", 4.8f); Column("未确认", 4); }
                Column("命中", 3);
                Column("伤害", 5.5f);
                ImGui.TableHeadersRow();
                foreach (var row in rows)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextWrapped(row.Name);
                    Number(row.Attempts); Number(row.Confirmed);
                    if (wide) { Number(row.Local); Number(row.Server); Number(row.Unknown); }
                    Number(row.Hits); Number(row.Damage);
                }
            }
            finally { ImGui.EndTable(); }
        }
        if (!wide && ImGui.TreeNode("拒绝与未确认明细"))
        {
            try
            {
                ImGui.TextWrapped("技能　本地拒绝 / 游戏拒绝 / 未确认");
                foreach (var r in rows)
                    ImGui.TextWrapped($"{r.Name}　{r.Local} / {r.Server} / {r.Unknown}");
            }
            finally { ImGui.TreePop(); }
        }
        if (!view.Observing) ImGui.TextWrapped("未接入游戏拒绝事件，缺少回执的请求列为未确认。");
        if (view.Guard.Length > 0 && ImGui.CollapsingHeader("高威力技能与防御")) ImGui.TextWrapped(view.Guard);
        if (ImGui.CollapsingHeader("循环等待与技能推荐")) ImGui.TextWrapped(view.Rotation);
        if (ImGui.CollapsingHeader("军用圣灵药判断")) ImGui.TextWrapped(view.Elixir);

        static void Number(long value)
        {
            ImGui.TableNextColumn();
            var text = value.ToString("N0");
            var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
            if (offset > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
            ImGui.TextWrapped(text);
        }
    }
}
