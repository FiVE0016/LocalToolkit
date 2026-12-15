using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using LocalToolkit.WinMan.Core;

namespace LocalToolkit.WinMan;

/// <summary>
/// 启动诊断（只读：只写日志，不改任何窗口状态、不写配置）。
///
/// 要回答两个问题：
/// 1. 启动时每个被托管的窗口「第一次真的出现在屏幕上」是什么时刻，谁先谁后、差多少毫秒；
/// 2. 配置里记的窗口名和窗口的真名是否一致，「按名字找窗口」能不能找得到。
///
/// 为什么需要第 2 条：本项目摆放和隐藏成员窗口用的是「按窗口名找窗口」，
/// 名字对不上时，窗口可能无法归入组合或随组合隐藏。
///
/// 判据说明：
/// - 「窗口对象出现」= ImGui 里已经存在这个窗口（按 ID 或名字找得到）；
/// - 「窗口可见」= 该窗口没被标成 Hidden、最近两帧内渲染过、并且左上角落在一块显示器的工作区内。
///   只按「渲染过」判断是不够的：未选中的窗口仍会执行原插件的绘制逻辑。
/// </summary>
internal sealed unsafe class StartupTrace
{
    private readonly IPluginLog log;
    private readonly WindowDiagnosticIds ids;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Dictionary<object, Entry> entries = new();
    private bool headerLogged;
    private bool summaryLogged;
    private long nextSummaryCheckMs;
    private long nextDumpMs;

    private sealed class Entry
    {
        public required string Label;
        public long ExistsMs = -1;
        public long VisibleMs = -1;
    }

    public StartupTrace(IPluginLog pluginLog, WindowDiagnosticIds ids)
    {
        log = pluginLog;
        this.ids = ids;
    }

    /// <summary>距本插件构造过去了多少毫秒。其它诊断日志用它对齐时间轴。</summary>
    public long ElapsedMs => clock.ElapsedMilliseconds;

    /// <summary>每帧调用一次（在组合窗口绘制之前），只读。</summary>
    public void Tick(IReadOnlyList<ManagedGroup> groups)
    {
        if (summaryLogged) return;
        var frame = ImGui.GetFrameCount();
        var areas = MonitorLayout.WorkAreas();

        if (!headerLogged)
        {
            headerLogged = true;
            var members = 0;
            foreach (var group in groups) members += group.Members.Count;
            log.Information("[启动诊断] 开始：距插件构造 {Ms} 毫秒；显示器 {Monitors} 块；组合 {Groups} 个、成员 {Members} 个。",
                ElapsedMs, areas.Count, groups.Count, members);
        }

        foreach (var group in groups)
        {
            var groupName = group.NativeName;
            Record(group, groupName, ImGuiP.FindWindowByName(groupName), "完整名", frame, areas);
            foreach (var member in group.Members)
            {
                var how = "窗口 ID";
                var window = ImGuiP.FindWindowByID(member.WindowId);
                if (window.Handle == null)
                {
                    window = ImGuiP.FindWindowByName(member.NativeName);
                    how = "完整名";
                }
                Record(member, member.NativeName, window, how, frame, areas);
            }
        }

        // 汇总：所有窗口都有了结果，或者已经等了 20 秒还没齐（那就按现状汇总，别一直挂着）。
        var now = ElapsedMs;
        if (now < nextSummaryCheckMs) return;
        nextSummaryCheckMs = now + 500;
        foreach (var entry in entries.Values)
        {
            if (entry.VisibleMs < 0 && now < 20000) return;
        }
        WriteSummary();
    }

    /// <summary>
    /// 诊断：列出「没被本插件托管、但还在画」的窗口，用来认出屏幕上那些多余的灰块到底是谁。
    /// 启动后每 5 秒列一次，60 秒后自动停止。
    /// </summary>
    public void DumpUnmanagedWindows(IReadOnlyList<ManagedGroup> groups, int frame)
    {
        var now = ElapsedMs;
        if (now < nextDumpMs || now > 60000) return;
        nextDumpMs = now + 5000;

        var managed = new HashSet<uint>();
        foreach (var group in groups)
            foreach (var member in group.Members)
                managed.Add(member.WindowId);

        var windows = ImGui.GetCurrentContext().Windows;
        var count = 0;
        for (var i = 0; i < windows.Size; i++)
        {
            var window = windows[i];
            if (window.Handle == null || window.IsFallbackWindow) continue;
            if ((window.Flags & ImGuiWindowFlags.ChildWindow) != 0) continue;
            if (managed.Contains(window.ID)) continue;
            if ((long)frame - (long)window.LastFrameActive > 5) continue;
            if (window.Handle->Hidden != 0) continue;
            if (++count > 24) break;
            log.Information("[窗口清单] 未托管的可见窗口 #{Window} | Pos {X:F0},{Y:F0} | Size {W:F0}×{H:F0} | 平台窗口={Owned}",
                ids.ImGuiId(window.ID), window.Pos.X, window.Pos.Y, window.SizeFull.X, window.SizeFull.Y, window.ViewportOwned);
        }
        log.Information("[窗口清单] 本轮共 {Total} 个窗口，其中未托管的可见窗口 {Count} 个。", windows.Size, count);
    }

    private void Record(object key, string configuredName, ImGuiWindowPtr window, string how,
        int frame, List<ScreenRect> areas)
    {
        if (!entries.TryGetValue(key, out var entry)) entries[key] = entry = new Entry { Label = ids.LabelFor(key) };
        if (window.Handle == null || window.Name == null) return;

        if (entry.ExistsMs < 0)
        {
            entry.ExistsMs = ElapsedMs;
            var real = Name(window);
            log.Information("[启动诊断] ①窗口对象出现 {Ms}ms | 按{How}找到 | 窗口 #{Window} | 名字一致={Same} | Pos {X:F0},{Y:F0} | 尺寸 {W:F0}×{H:F0} | Hidden={Hidden} | 帧龄={Age} | {Label}",
                entry.ExistsMs, how, ids.ImGuiId(window.ID),
                string.Equals(configuredName, real, StringComparison.Ordinal),
                window.Pos.X, window.Pos.Y, window.SizeFull.X, window.SizeFull.Y,
                window.Handle->Hidden, (long)frame - (long)window.LastFrameActive, entry.Label);
        }

        if (entry.VisibleMs >= 0) return;
        var age = (long)frame - (long)window.LastFrameActive;
        if (window.Handle->Hidden != 0 || age > 2) return;
        if (!OnAnyMonitor(window.Pos, areas)) return;
        entry.VisibleMs = ElapsedMs;
        log.Information("[启动诊断] ②窗口可见 {Ms}ms | Pos {X:F0},{Y:F0} | 尺寸 {W:F0}×{H:F0} | 帧龄={Age} | {Label}",
            entry.VisibleMs, window.Pos.X, window.Pos.Y, window.SizeFull.X, window.SizeFull.Y, age, entry.Label);
    }

    private void WriteSummary()    {
        summaryLogged = true;
        var ordered = entries.Values
            .OrderBy(entry => entry.VisibleMs < 0 ? long.MaxValue : entry.VisibleMs)
            .ToList();
        log.Information("[启动诊断] 汇总：共记录 {Total} 个窗口，按「第一次真正可见」排序（从未可见的排最后）。", ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            log.Information("[启动诊断]   第 {Index} 位 | 可见 {Visible} | 对象出现 {Exists} | {Label}",
                i + 1,
                entry.VisibleMs >= 0 ? entry.VisibleMs + "ms" : "从未",
                entry.ExistsMs >= 0 ? entry.ExistsMs + "ms" : "从未",
                entry.Label);
        }
    }

    /// <summary>窗口左上角是否落在某一块显示器的工作区内（挪到屏幕外的窗口不会满足）。</summary>
    private static bool OnAnyMonitor(Vector2 pos, List<ScreenRect> areas)
    {
        foreach (var area in areas)
        {
            if (pos.X >= area.X && pos.X < area.Right && pos.Y >= area.Y && pos.Y < area.Bottom) return true;
        }
        return false;
    }

    private static string Name(ImGuiWindowPtr window) => Marshal.PtrToStringUTF8((nint)window.Name) ?? string.Empty;
}
