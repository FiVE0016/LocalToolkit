using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace LocalToolkit.WinMan;

internal sealed partial class WindowManagerModule
{
    private readonly record struct LauncherKey(Guid Id, string Internal, bool Dev)
    {
        internal static LauncherKey From(IExposedPlugin plugin) =>
            new(plugin.Manifest?.WorkingPluginId ?? Guid.Empty, plugin.InternalName, plugin.IsDev);
    }

    private sealed record LauncherItem(LauncherKey Key, IExposedPlugin Plugin, string Name, string Initials,
        string Widget, bool Loaded, bool Main, bool Settings);

    private LauncherIcons? launcherIcons;
    private LauncherItem[] launcherEntries = [];
    private (LauncherKey Key, bool Settings)? launchRequest;
    private long lastLauncherDraw, nextLauncherRefresh;
    private string launcherFilter = "";
    private string? launcherError, launcherSaveError, launcherListError;

    private static string Initials(string title)
    {
        var tokens = title.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 2)
            return (StringInfo.GetNextTextElement(tokens[0]) + StringInfo.GetNextTextElement(tokens[1])).ToUpperInvariant();
        var capitals = string.Concat(title.Where(char.IsUpper).Take(2));
        if (capitals.Length == 2) return capitals;
        var starts = StringInfo.ParseCombiningCharacters(title);
        return (starts.Length > 2 ? title[..starts[2]] : title).ToUpperInvariant();
    }

    private void RefreshLauncher(long now)
    {
        if (now < nextLauncherRefresh) return;
        nextLauncherRefresh = now + 1500;
        try
        {
            var items = new List<LauncherItem>();
            foreach (var plugin in pi.InstalledPlugins)
            {
                if (plugin == null) continue;
                var key = LauncherKey.From(plugin);
                var name = string.IsNullOrWhiteSpace(plugin.Name) ? key.Internal : plugin.Name;
                var loaded = plugin.IsLoaded;
                items.Add(new(key, plugin, name, Initials(name), $"{key.Id:N}:{key.Internal}:{key.Dev}",
                    loaded, loaded && plugin.HasMainUi, loaded && plugin.HasConfigUi));
            }
            var sorted = items.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Key.Internal, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Key.Id).ToArray();
            if (sorted.Length != launcherEntries.Length || sorted.Where((row, i) =>
                    row.Key != launcherEntries[i].Key ||
                    !ReferenceEquals(row.Plugin.Manifest, launcherEntries[i].Plugin.Manifest)).Any())
                launcherIcons?.Invalidate();
            launcherListError = null;
            launcherEntries = sorted;
        }
        catch (Exception ex)
        {
            launcherListError = $"插件列表暂时不可用，稍后重试。{DiagnosticPrivacy.Error(ex)}";
        }
    }

    private void DrawLauncher()
    {
        var now = lastLauncherDraw = Environment.TickCount64;
        RefreshLauncher(now);
        var em = ImGui.GetFontSize();
        var names = preferences?.Current.LauncherShowNames ?? true;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(ToolboxUi.Accent, $"插件速启  {launcherEntries.Length}");
        ToolboxHelp.SameLineIfFits(em * 9);
        if (ToolboxUi.Toggle("显示插件名称", ref names) && preferences != null)
        {
            try
            {
                preferences.Update(next => next.LauncherShowNames = names);
                launcherSaveError = null;
            }
            catch (Exception ex)
            {
                names = preferences.Current.LauncherShowNames;
                launcherSaveError = $"显示偏好保存失败。{DiagnosticPrivacy.Error(ex)}";
            }
        }
        ToolboxHelp.Inline(MaintenanceHelpTopics.Launcher);
        ImGui.TextWrapped("点击图标左半边打开，右半边设置。灰色区域不可用。");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##launcherFilter", "按插件名称筛选", ref launcherFilter, 96);
        if (launcherListError != null) ImGui.TextWrapped(launcherListError);
        if (launcherError != null) ImGui.TextWrapped(launcherError);
        if (launcherSaveError != null) ImGui.TextWrapped(launcherSaveError);
        ImGui.Spacing();

        var query = launcherFilter.Trim();
        var columns = Math.Clamp((int)(ImGui.GetContentRegionAvail().X / (em * (names ? 6.6f : 4.65f))), 1, 24);
        if (!ImGui.BeginTable("##launcherGrid", columns, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoSavedSettings))
            return;
        var count = 0;
        try
        {
            foreach (var row in launcherEntries)
            {
                if (query.Length != 0 && !row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !row.Key.Internal.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                ++count;
                if (!ImGui.TableNextColumn()) continue;
                var width = MathF.Max(1, MathF.Floor(ImGui.GetContentRegionAvail().X));
                var side = MathF.Max(2, MathF.Floor(MathF.Min(3.7f * em, width) / 2) * 2);
                ImGui.PushID(row.Widget);
                try
                {
                    var icon = ImGui.IsRectVisible(new Vector2(width, side))
                        ? (launcherIcons ??= new LauncherIcons()).Get(row.Plugin) : null;
                    var hit = LauncherGrid.DrawTile(row.Name, row.Initials, row.Loaded, row.Main, row.Settings,
                        names, width, side, icon);
                    if (hit != 0) QueueLaunch(row.Plugin, hit == 2);
                }
                finally { ImGui.PopID(); }
            }
        }
        finally { ImGui.EndTable(); }
        if (count == 0) ImGui.TextDisabled(query.Length > 0 ? "没有匹配的插件" : "未找到已安装的插件");
    }

    // UI callbacks can toggle windows. Dispatch once after the draw call, resolving
    // the exact installed copy again so a reload cannot redirect the click.
    private void QueueLaunch(IExposedPlugin plugin, bool configUi)
    {
        launcherError = null;
        launchRequest = (LauncherKey.From(plugin), configUi);
    }

    private void UpdateLauncher(bool loggingOut)
    {
        if (lastLauncherDraw != 0 && (loggingOut || Environment.TickCount64 - lastLauncherDraw > 5000))
        {
            lastLauncherDraw = nextLauncherRefresh = 0;
            launcherEntries = [];
            launcherIcons?.Invalidate();
        }
        if (launchRequest is not { } request) return;
        launchRequest = null;
        if (loggingOut || disposed) return;
        nextLauncherRefresh = 0;
        try
        {
            IExposedPlugin? exact = null;
            var copies = 0;
            foreach (var plugin in pi.InstalledPlugins)
            {
                if (plugin == null || plugin.InternalName != request.Key.Internal) continue;
                ++copies;
                if (LauncherKey.From(plugin) != request.Key) continue;
                if (exact != null) { launcherError = "发现重复插件实例，已取消打开。"; return; }
                exact = plugin;
            }
            if (exact == null || !exact.IsLoaded)
            {
                launcherError = "该插件已卸载或尚未加载。";
                return;
            }
            if (!(request.Settings ? exact.HasConfigUi : exact.HasMainUi))
            {
                launcherError = request.Settings ? "该插件未提供设置入口。" : "该插件未提供主界面入口。";
                return;
            }

            var member = copies == 1 && manager?.Ready == true && manager.Error == null
                ? LauncherMember(exact, request.Settings) : null;
            if (member is not { HasRendered: true, RestoreOnStartup: true })
            {
                if (request.Settings) exact.OpenConfigUi();
                else exact.OpenMainUi();
            }
            if (member != null) manager?.RevealWindow(member.NativeName);
        }
        catch (Exception ex)
        {
            launcherError = $"插件界面打开失败。{DiagnosticPrivacy.Error(ex)}";
            log.Warning("[插件速启] 处理插件入口失败。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    private ManagedMember? LauncherMember(IExposedPlugin plugin, bool settings)
    {
        ManagedMember? found = null;
        foreach (var group in config.Groups)
        {
            if (!group.Open) continue;
            foreach (var member in group.Members)
            {
                if (!string.Equals(member.OwnerInternalName, plugin.InternalName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var name = member.NativeName;
                // An owner can have meters, HUDs and other secondary windows
                // with no matching installer entry. Do not activate these by name alone.
                if (plugin.InternalName == "DalamudActCompat")
                {
                    if (!name.Contains("###DalamudActCompatControlCenter", StringComparison.Ordinal)) continue;
                }
                else if (plugin.InternalName == "LocalToolkit")
                {
                    if (!IsSettingsWindow(member)) continue;
                }
                else
                {
                    if (ShouldOpenConfig(member, plugin) != settings) continue;
                    if (!RestoreMatch.WantsConfigUi(name) && !MainWindowName(name, plugin)) continue;
                }
                if (found != null) return null;
                found = member;
            }
        }
        return found;
    }

    private static bool MainWindowName(string native, IExposedPlugin plugin)
    {
        var key = RestoreMatch.Normalize(RestoreMatch.WindowKey(native).ToString()).TrimStart('#');
        var id = RestoreMatch.Normalize(plugin.InternalName);
        return key == id || key == RestoreMatch.Normalize(plugin.Name) ||
            key == "main" + id || key == id + ".mainwindow" || key == id + ".newmainwindow";
    }
}
