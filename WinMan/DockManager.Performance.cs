using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace LocalToolkit.WinMan;

internal sealed unsafe partial class DockManager
{
    internal int IndependentWindowCount { get; private set; }
    internal int IndependentInsideGame { get; private set; }
    internal long IndependentPixels { get; private set; }
    internal FrameStats.Sample LatestTiming => frameStats.Latest;

    private static bool InsideGame(ImGuiViewportPtr main, Vector2 pos, Vector2 size)
        => pos.X >= main.Pos.X && pos.Y >= main.Pos.Y &&
           pos.X + size.X <= main.Pos.X + main.Size.X && pos.Y + size.Y <= main.Pos.Y + main.Size.Y;

    // 仅给工具箱自己定位的固定窗口指定主视口。可拖动窗口和其他插件保留 ImGui 的跨界处理。
    private void PreferGameViewport(Vector2 pos, Vector2 size)
    {
        if (!config.MultiMonitorPerformance || (ImGui.GetIO().ConfigFlags & ImGuiConfigFlags.ViewportsEnable) == 0) return;
        var main = ImGui.GetMainViewport();
        if (InsideGame(main, pos, size)) ImGui.SetNextWindowViewport(main.ID);
    }

    // 在 EndFramePre 的隐藏处理和 ImGui 的可见视口筛选之后，统计交给平台后端的窗口。
    // 此时新视口的系统句柄可能还没创建，不能据此排除它。
    private void AfterEndFrame(ImGuiContext* context, ImGuiContextHook* hook)
    {
        if (disposed || Error != null || (nint)context != contextAddress) return;
        try
        {
            if (IsUnloading()) return;
            var start = Stopwatch.GetTimestamp();
            var main = ImGui.GetMainViewport();
            var views = ImGui.GetPlatformIO().Viewports;
            var count = 0;
            var inside = 0;
            long pixels = 0;
            for (var i = 0; i < views.Size; i++)
            {
                var view = views[i];
                if (view.Handle == null || view.ID == main.ID || (view.Flags & ImGuiViewportFlags.Minimized) != 0 ||
                    view.Size.X <= 0 || view.Size.Y <= 0) continue;
                count++;
                if (InsideGame(main, view.Pos, view.Size)) inside++;
                pixels += (long)view.Size.X * (long)view.Size.Y;
            }
            IndependentWindowCount = count;
            IndependentInsideGame = inside;
            IndependentPixels = pixels;
            frameStats.AddWork(Stopwatch.GetTimestamp() - start);
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void LogFrameReport(FrameStats.Sample sample, bool multi)
    {
        var mode = !multi ? "多屏未启用" : config.MultiMonitorPerformance ? "多屏性能优化"
            : config.ForceSeparateWindows ? "强制独立" : "自动合并";
        var members = 0;
        foreach (var group in config.Groups) members += group.Members.Count;
        var size = memberSizeInfo is { } info
            ? $"，选中{DiagnosticIds.LabelFor(info.Member)} 期望 {info.Target.X:F0}×{info.Target.Y:F0}，实际 {info.Actual.X:F0}×{info.Actual.Y:F0}"
            : string.Empty;
        log.Information($"帧统计：{mode}，{sample.Count} 帧，{sample.Summary}，独立窗口 {IndependentWindowCount} 个（游戏内 {IndependentInsideGame}，峰值 {sample.PeakWindows}），共 {IndependentPixels} 像素，成员记录 {members} 条{(hidden ? "，全局隐藏" : "")}{size}");
    }
}
