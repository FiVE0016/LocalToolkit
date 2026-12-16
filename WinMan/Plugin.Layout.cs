using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit.WinMan;

internal sealed partial class WindowManagerModule
{
    private const string QuickTitle = "PvP 战斗小窗###LocalToolkit.Pvp.Quick";
    private static readonly string DisplayVersion = typeof(WindowManagerModule).Assembly.GetName().Version?.ToString() ?? "";
    private readonly ToolboxPreferences? preferences;
    private readonly PvpCombatModule? combat;
    private static readonly string[] PageTitles = ["PvP", "战斗", "窗口管理", "道具与收纳", "插件汉化", "插件速启", "维护", "使用说明"];
    private static readonly string[] WindowTabs = ["窗口与组合", "行为设置", "选项卡顺序"];
    private ToolPage page = ToolPage.Pvp;
    private int windowTab;
    private string search = "";
    private bool favorites;
    private ToolLink? destination;
    private string? favoriteError;
    private string? lastQuery;
    private HashSet<string>? lastFavorites;
    private ToolLink[] results = [];

    private void DrawSettings()
    {
        var focus = focusRequested;
        focusRequested = false;
        var visible = BeginSettingsWindow(ref open, focus);
        try
        {
            if (!visible) return;
            var font = ImGui.GetFontSize();
            var rail = ImGui.GetContentRegionAvail().X >= font * 35;
            if (rail)
            {
                ImGui.PushStyleColor(ImGuiCol.ChildBg, ToolboxUi.Rail);
                try
                {
                    var shown = ImGui.BeginChild("##navigation", new Vector2(font * 8.8f, 0), true);
                    try { if (shown) DrawRail(); }
                    finally { ImGui.EndChild(); }
                }
                finally { ImGui.PopStyleColor(); }
                ImGui.SameLine();
            }
            else DrawCompactNav();
            var body = ImGui.BeginChild("##body", Vector2.Zero, false);
            try
            {
                if (!body) return;
                DrawSearchBar();
                if (commandNotice != null) ImGui.TextWrapped(commandNotice);
                if (favoriteError != null) ImGui.TextWrapped(favoriteError);
                var listing = favorites || !string.IsNullOrWhiteSpace(search);
                var id = listing ? "##find" : $"##page{(int)page}.{windowTab}";
                if (!listing && page == ToolPage.Manual) { ToolboxHelp.DrawManual(); return; }
                ImGui.PushStyleColor(ImGuiCol.ChildBg, ToolboxUi.Surface);
                try
                {
                    var content = ImGui.BeginChild(id, Vector2.Zero, true);
                    try
                    {
                        if (!content) return;
                        if (listing) DrawResults();
                        else DrawPage();
                    }
                    finally { ImGui.EndChild(); }
                }
                finally { ImGui.PopStyleColor(); }
            }
            finally { ImGui.EndChild(); }
        }
        finally { ImGui.End(); }
    }

    private void Navigate(ToolPage next, ToolLink? link = null)
    {
        orderDrag.Reset();
        page = next;
        search = "";
        favorites = false;
        destination = link;
        if (link == null) return;
        if (next == ToolPage.Windows) windowTab = link.WindowTab;
        if (next == ToolPage.Pvp) MaintenancePanel.SelectPvpTopic(link.Topic);
    }

    private void DrawRail()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(.16f, .5f));
        try
        {
            for (var i = 0; i < PageTitles.Length; i++)
            {
                if (i is 0 or 2 || i == (int)ToolPage.Maintenance)
                {
                    if (i != 0) ImGui.Spacing();
                    ImGui.TextDisabled(i == 0 ? "战斗设置" : i == 2 ? "工具" : "系统");
                }
                var active = (int)page == i && !favorites && string.IsNullOrWhiteSpace(search);
                if (!active) ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
                try { if (ToolboxUi.Tab(PageTitles[i], active, -1)) Navigate((ToolPage)i); }
                finally { if (!active) ImGui.PopStyleColor(); }
                if (active)
                {
                    var at = ImGui.GetItemRectMin();
                    ImGui.GetWindowDrawList().AddRectFilled(at, new Vector2(at.X + 3, ImGui.GetItemRectMax().Y),
                        ImGui.GetColorU32(ToolboxUi.Accent), 1);
                }
            }
        }
        finally { ImGui.PopStyleVar(); }
        ImGui.Spacing();
        ImGui.Separator();
        if (ImGui.SmallButton("隐藏全部")) commands.ProcessCommand("/xlui hide");
        ToolboxHelp.Inline(WindowHelpTopics.ToggleAll);
        ImGui.TextDisabled(DisplayVersion);
    }

    private void DrawCompactNav()
    {
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 10));
        if (ImGui.BeginCombo("##sections", PageTitles[(int)page]))
        {
            try
            {
                for (var i = 0; i < PageTitles.Length; i++)
                    if (ImGui.Selectable(PageTitles[i], (int)page == i)) Navigate((ToolPage)i);
            }
            finally { ImGui.EndCombo(); }
        }
        ToolboxHelp.SameLineIfFits(ImGui.GetFontSize() * 7);
        if (ImGui.SmallButton("隐藏全部")) commands.ProcessCommand("/xlui hide");
        ToolboxHelp.Inline(WindowHelpTopics.ToggleAll);
    }

    private void DrawSearchBar()
    {
        var input = ImGui.GetContentRegionAvail().X - ImGui.GetFontSize() * 8.6f;
        ImGui.SetNextItemWidth(Math.Max(ImGui.GetFontSize() * 6, input));
        if (ImGui.InputTextWithHint("##toolSearch", "搜索功能、职业或命令", ref search, 96))
        {
            favorites = false;
            destination = null;
        }
        ToolboxHelp.SameLineIfFits(ImGui.GetFontSize() * 3.4f);
        if (ToolboxUi.Tab("收藏", favorites)) { favorites = !favorites; search = ""; }
        if (favorites || search.Length > 0)
        {
            ToolboxHelp.SameLineIfFits(ImGui.GetFontSize() * 3.4f);
            if (ImGui.Button("返回")) Navigate(page);
        }
    }

    private void DrawFavorite(HelpTopic topic)
    {
        if (preferences == null) return;
        var exists = preferences.Current.FavoriteTools?.Contains(topic.Title) == true;
        if (!ImGui.SmallButton(exists ? "取消收藏" : "收藏")) return;
        try
        {
            preferences.Update(c =>
            {
                if (exists) c.FavoriteTools.Remove(topic.Title);
                else c.FavoriteTools.Add(topic.Title);
            });
            favoriteError = null;
        }
        catch (Exception ex)
        {
            favoriteError = "收藏未能保存，原设置已保留。";
            log.Warning("收藏保存失败。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    private void DrawResults()
    {
        ToolboxUi.Section(favorites ? "常用功能" : "搜索结果");
        var key = favorites ? null : search.Trim();
        var saved = favorites ? preferences?.Current.FavoriteTools : null;
        // Settings are copy-on-write. Only reindex after an edit or a new search.
        if (key != lastQuery || !ReferenceEquals(saved, lastFavorites))
        {
            results = key == null
                ? ToolLink.All.Where(x => saved?.Contains(x.Topic.Title) == true).ToArray()
                : ToolLink.All.Where(x => x.Matches(key)).OrderByDescending(x =>
                    x.Topic.Title.Contains(key, StringComparison.OrdinalIgnoreCase)).ToArray();
            lastQuery = key;
            lastFavorites = saved;
            ImGui.SetScrollY(0);
        }
        foreach (var link in results)
        {
            ImGui.PushID(link.Topic.Title);
            try
            {
                ImGui.TextDisabled(link.Section);
                ImGui.TextWrapped(link.Topic.Title);
                ToolboxHelp.Inline(link.Topic);
                if (ImGui.SmallButton("前往设置")) { Navigate(link.Page, link); return; }
                ImGui.SameLine();
                DrawFavorite(link.Topic);
                ImGui.Separator();
            }
            finally { ImGui.PopID(); }
        }
        if (results.Length == 0) ImGui.TextWrapped(favorites
            ? "点击设置旁的问号或搜索功能，选择「收藏」即可加入这里。"
            : "没有找到相关功能。可以试试「列阵」「身位」或「/ltpvp」。");
    }

    private void DrawPage()
    {
        var windowError = error ?? manager?.Error;
        var ready = windowError == null && manager?.Ready == true;
        if (destination is { } target)
        {
            ImGui.SetScrollY(0);
            ToolboxUi.Jump = target;
            destination = null;
        }
        if (windowError != null) ImGui.TextWrapped(windowError);
        if (page == ToolPage.Windows)
        {
            for (var i = 0; i < WindowTabs.Length; i++)
            {
                if (i > 0) ToolboxHelp.SameLineIfFits(ImGui.CalcTextSize(WindowTabs[i]).X + 2 * ImGui.GetStyle().FramePadding.X);
                if (ToolboxUi.Tab(WindowTabs[i], i == windowTab)) { windowTab = i; orderDrag.Reset(); }
            }
            ImGui.Separator();
            if (!ready) { ImGui.TextWrapped("等待窗口管理就绪，其他页面仍可使用。"); return; }
            if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.DockingEnable) == 0)
                ImGui.TextWrapped("卫月原生停靠已关闭。仍可托管符合条件的窗口。");
            if ((ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0)
                ImGui.TextWrapped("跨屏窗口未生效。请确认卫月允许窗口移出游戏，且游戏使用窗口化或无边框模式。");
            if (windowTab == 0) { DrawGroups(); DrawCandidates(); }
            else if (windowTab == 1) DrawBehaviorColumn();
            else DrawOrderColumn();
            return;
        }
        switch (page)
        {
            case ToolPage.Pvp: drawPvp?.Invoke(); break;
            case ToolPage.Combat: drawCombat?.Invoke(); break;
            case ToolPage.Items: drawItems?.Invoke(); break;
            case ToolPage.Languages: drawTranslations?.Invoke(); break;
            case ToolPage.Launcher: DrawLauncher(); break;
            case ToolPage.Maintenance: DrawAdvancedColumn(ready); break;
        }
    }

    private void DrawQuick(PvpCombatModule pvp)
    {
        var font = ImGui.GetFontSize();
        ImGui.SetNextWindowSize(new Vector2(font * 17.8f, font * 25f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(font * 14, font * 10), new Vector2(float.MaxValue));
        var show = pvp.QuickOpen;
        var visible = ImGui.Begin(QuickTitle, ref show);
        pvp.QuickOpen = show;
        try
        {
            if (!visible) return;
            MaintenancePanel.DrawPvpQuick(pvp);
            if (ImGui.Button("打开详细设置", new Vector2(-1, 0))) { Navigate(ToolPage.Pvp); Show(); }
        }
        finally { ImGui.End(); }
    }
}
