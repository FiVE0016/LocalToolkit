namespace LocalToolkit.WinMan;

/// <summary>
/// 认领窗口归属的纯逻辑：只处理字符串，不引用 ImGui 与卫月接口，
/// 因此可以脱离游戏单独跑测试（见 restore-tests 项目）。
/// </summary>
internal static class RestoreMatch
{
    internal readonly record struct PluginName(string InternalName, string Name);

    public static ReadOnlySpan<char> WindowKey(string name)
    {
        // ImGui retains the text after the final ### when the display title changes.
        var suffix = name.LastIndexOf("###", StringComparison.Ordinal);
        return name.AsSpan(suffix < 0 ? 0 : suffix);
    }

    /// <summary>去掉空白并转小写，用于比对插件名称。</summary>
    public static string Normalize(string? value) =>
        string.IsNullOrEmpty(value) ? string.Empty : string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    /// <summary>标题或窗口 ID 里带「设置/配置/config/settings」时，优先打开插件的设置界面。</summary>
    public static bool WantsConfigUi(string nativeName)
    {
        var name = Normalize(nativeName);
        return name.Contains("settings", StringComparison.Ordinal)
            || name.Contains("config", StringComparison.Ordinal)
            || name.Contains("设置", StringComparison.Ordinal)
            || name.Contains("配置", StringComparison.Ordinal);
    }

    /// <summary>卫月自带的插件安装器、设置窗口没有对应的插件条目，只能靠命令打开。</summary>
    public static bool TryGetDalamudCommand(string nativeName, out string command)
    {
        command = string.Empty;
        var name = Normalize(WindowKey(nativeName).ToString());
        if (name is "###xlplugininstaller" or "xlplugininstaller" or "插件安装器")
        {
            command = "/xlplugins";
            return true;
        }
        if (name is "###xlsettings" or "###xlsettings2" or "xlsettings" or "xlsettings2" or "dalamud设置")
        {
            command = "/xlsettings";
            return true;
        }
        return false;
    }

    /// <summary>按窗口名在插件列表里找归属，返回 InternalName；找不到返回 null。</summary>
    public static string? Match(string nativeName, IReadOnlyList<PluginName> plugins)
    {
        var suffix = WindowKey(nativeName);
        var windowId = suffix.StartsWith("###", StringComparison.Ordinal) ? Normalize(suffix[3..].ToString()) : string.Empty;
        var title = Normalize(nativeName.Split("###", 2, StringSplitOptions.None)[0]);
        (int Rank, int Length) best = default;
        string? match = null;
        var ambiguous = false;
        foreach (var plugin in plugins)
        {
            var internalName = Normalize(plugin.InternalName);
            if (internalName.Length == 0) continue;
            var displayName = Normalize(plugin.Name);
            var score = windowId == internalName ? (6, internalName.Length)
                : internalName.Length >= 4 && windowId.Contains(internalName, StringComparison.Ordinal) ? (5, internalName.Length)
                : displayName.Length > 0 && title == displayName ? (4, displayName.Length)
                : title == internalName ? (4, internalName.Length)
                : displayName.Length >= 4 && title.Contains(displayName, StringComparison.Ordinal) ? (3, displayName.Length)
                : internalName.Length >= 4 && title.Contains(internalName, StringComparison.Ordinal) ? (3, internalName.Length)
                : default;
            if (score.Item1 == 0) continue;
            var comparison = score.CompareTo(best);
            if (comparison > 0)
            {
                best = score;
                match = plugin.InternalName;
                ambiguous = false;
            }
            else if (comparison == 0 && !string.Equals(match, plugin.InternalName, StringComparison.OrdinalIgnoreCase))
            {
                ambiguous = true;
            }
        }
        return ambiguous ? null : match;
    }
}
