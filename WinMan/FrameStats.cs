using System.Diagnostics;

namespace LocalToolkit.WinMan;

/// <summary>
/// 按需统计帧率与窗口布局回调耗时。
/// </summary>
internal sealed class FrameStats
{
    private long ticks;
    private int frames;
    private float lastFramerate;
    private long sampleStart;

    public void Add(long callbackStart, float framerate)
    {
        if (frames == 0) sampleStart = callbackStart;
        ticks += Stopwatch.GetTimestamp() - callbackStart;
        frames++;
        lastFramerate = framerate;
    }

    /// <summary>每 5 秒返回一次统计文本，其他时候返回 null。</summary>
    public string? TakeReport(int members, bool separateViewports, bool hidden, string memberInfo)
    {
        if (frames == 0) return null;
        var elapsed = Stopwatch.GetElapsedTime(sampleStart);
        if (elapsed.TotalSeconds < 5) return null;
        var averageMs = ticks * 1000.0 / Stopwatch.Frequency / frames;
        var actualFps = frames / elapsed.TotalSeconds;
        var report = $"帧统计：ImGui 报 {lastFramerate:F1} 帧/秒，实测 {actualFps:F1} 帧/秒，"
            + $"窗口布局回调平均 {averageMs:F2} 毫秒，成员 {members} 个，窗口独立={(separateViewports ? "开" : "关")}"
            + $"{(hidden ? "，整组已隐藏" : string.Empty)}"
            + (string.IsNullOrEmpty(memberInfo) ? string.Empty : "；" + memberInfo);
        Reset();
        return report;
    }

    public void Reset()
    {
        ticks = 0;
        frames = 0;
    }
}
