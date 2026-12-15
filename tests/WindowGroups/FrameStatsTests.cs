using System.Diagnostics;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    static void TestFrameStats()
    {
        var settings = JsonConvert.DeserializeObject("""{"SeparateViewports":true}""", T("Configuration"))!;
        Check(Read(settings, "MultiMonitorPerformance") is false && Read(settings, "ForceSeparateWindows") is true,
            "existing layouts preserve their independent-window preference");
        Write(settings, "MultiMonitorPerformance", true);
        var json = JsonConvert.SerializeObject(settings);
        settings = JsonConvert.DeserializeObject(json, T("Configuration"))!;
        Check(Read(settings, "MultiMonitorPerformance") is true && Read(settings, "SeparateViewports") is true &&
            Read(settings, "ForceSeparateWindows") is false && !json.Contains("ForceSeparateWindows"),
            "performance mode and underlying preference round-trip independently");

        var type = T("FrameStats");
        var stats = Activator.CreateInstance(type)!;
        var begin = type.GetMethod("BeginFrame", B)!;
        var add = type.GetMethod("AddWork", B)!;
        object? Tick(int ms, int windows = 1, bool multi = true, bool hidden = false)
            => begin.Invoke(stats, [ms * Stopwatch.Frequency / 1000, settings, multi, hidden, windows]);
        object Latest() => Read(stats, "Latest")!;
        static bool Near(object report, string key, double expected)
            => Read(report, key) is double value && Math.Abs(value - expected) < 0.0001;
        object? report = null;
        for (var i = 0; i <= 500; i++)
        {
            report ??= Tick(i * 10);
            if (i == 99) Check(Read(Latest(), "Count") is 0, "no partial second is reported");
        }
        Check(report == null && Read(Latest(), "Count") is 100 && Near(Latest(), "Fps", 100) &&
            Near(Latest(), "AverageMs", 10), "live rates use complete frame intervals even with file logging off");
        Write(settings, "LogFrameStats", true);
        Check(Tick(5010) == null && Read(Latest(), "Count") is 0, "a mode change discards the transition interval");
        for (var i = 1; i <= 500; i++)
        {
            add.Invoke(stats, [Stopwatch.Frequency * 4 / 10000]);
            add.Invoke(stats, [Stopwatch.Frequency * 6 / 10000]);
            report = Tick(5010 + i * 10, i == 31 ? 7 : 2);
            if (report != null && i < 500) throw new Exception("Premature stats report");
        }
        Check(report != null && Read(report, "Count") is 500 && Read(report, "PeakWindows") is 7 &&
            Near(report, "Fps", 100) && Near(report, "LongestMs", 10) && Near(report, "ManagerMs", 1),
            "five-second report includes peak independent windows and all manager callbacks");
        Check(Read(Latest(), "PeakWindows") is 2 && Near(Latest(), "ManagerMs", 1),
            "one-second live stats are independent from the log period");
        Tick(10110);
        Tick(11010);
        Check(Read(Latest(), "Count") is 2 && Near(Latest(), "AverageMs", 500) &&
            Near(Latest(), "LongestMs", 900), "long intervals are measured separately from the average");
        Write(settings, "MultiMonitorPerformance", false);
        Check(Tick(12010) == null && Read(Latest(), "Count") is 0, "toggling optimization clears old performance data");
        Tick(13010);
        Check(Tick(14010, hidden: true) == null && Read(Latest(), "Count") is 0, "hiding windows starts a new sample");
        Tick(15010, hidden: true);
        Check(Tick(16010, multi: false, hidden: true) == null && Read(Latest(), "Count") is 0,
            "a change in Dalamud multi-viewport support starts a new sample");
    }
}
