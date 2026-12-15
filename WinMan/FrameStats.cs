using System.Diagnostics;

namespace LocalToolkit.WinMan;

/// <summary>帧间隔从相邻两次 NewFramePre 计算。窗口管理耗时只累加自己的回调。</summary>
internal sealed class FrameStats
{
    internal struct Sample
    {
        private long elapsed;
        private long longest;
        private long work;
        public int Count { get; private set; }
        public int PeakWindows { get; private set; }
        public readonly double Seconds => elapsed / (double)Stopwatch.Frequency;
        public readonly double Fps => elapsed > 0 ? Count / Seconds : 0;
        public readonly double AverageMs => Count > 0 ? Seconds * 1000 / Count : 0;
        public readonly double LongestMs => longest * 1000.0 / Stopwatch.Frequency;
        public readonly double ManagerMs => Count > 0 ? work * 1000.0 / Stopwatch.Frequency / Count : 0;

        internal void Add(long interval, long managerTicks, int windows)
        {
            Count++;
            elapsed += interval;
            work += managerTicks;
            longest = Math.Max(longest, interval);
            PeakWindows = Math.Max(PeakWindows, windows);
        }

        public readonly string Summary => $"{Fps:F1} FPS，平均帧间隔 {AverageMs:F2} ms，最长 {LongestMs:F2} ms，窗口管理平均 {ManagerMs:F2} ms";
    }

    private Sample live, log;
    private long? previousStart;
    private long workTicks;
    private (bool Multi, bool Optimize, bool ForceSeparate, bool Logging, bool Hidden) mode;
    public Sample Latest { get; private set; }

    public void AddWork(long ticks) => workTicks += ticks;

    // 第一次调用只记起点。切换策略时丢弃跨模式的那一帧，避免把切换前的数字算到新模式。
    public Sample? BeginFrame(long now, Configuration config, bool multi, bool hidden, int windows)
    {
        var current = (multi, config.MultiMonitorPerformance, config.ForceSeparateWindows, config.LogFrameStats, hidden);
        var start = previousStart;
        var work = workTicks;
        previousStart = now;
        workTicks = 0;
        if (start == null || now <= start.Value || mode != current)
        {
            mode = current;
            live = log = Latest = default;
            return null;
        }
        var interval = now - start.Value;
        live.Add(interval, work, windows);
        if (live.Seconds >= 1)
        {
            Latest = live;
            live = default;
        }
        if (!config.LogFrameStats) return null;
        log.Add(interval, work, windows);
        if (log.Seconds < 5) return null;
        var report = log;
        log = default;
        return report;
    }
}
