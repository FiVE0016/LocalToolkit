namespace LocalToolkit;

internal enum ElixirCheck
{
    Disabled, Full, Moving, Player, Npc, Waiting, Busy, NotReady, Submitted
}

internal enum RotationCheck
{
    Manual, Casting, Queue, Locked, Guard, Reply, SoftTarget, Control, Wrath, Busy, Changed, Pause, Missing,
    NoEnemy, Obstructed, OutOfRange, Turn, Gcd, Skill, Other, Immune, Distant, Mounted, Unavailable, MovingCast, ExternalReply
}

// Reasons are counted per eligibility check, not per use, enemy or frame.
// The gauge belongs to this match only and never influences action selection.
internal sealed class PvpMatchDiagnostics
{
    private readonly int[] checks = new int[Enum.GetValues<ElixirCheck>().Length];
    private static readonly string[] Labels =
        ["选项关闭", "无需恢复", "移动中", "敌方玩家", "敌对单位", "未站满 1 秒", "操作暂停", "技能未就绪", "已提交"];
    internal PvpMountWindow Mount { get; } = new();
    private long lastGauge;
    private bool wasMounted;
    internal long MountedFullMs { get; private set; }
    private bool full;
    internal int Peak { get; private set; }
    internal int Capacity { get; private set; }
    internal long FullMs { get; private set; }
    internal long BestRestMs { get; private set; }
    private bool hasChecks;
    internal bool HasChecks => hasChecks || Mount.Attempts != 0 || Mount.EnemyHolds != 0;
    private readonly int[] waits = new int[Enum.GetValues<RotationCheck>().Length];
    private static readonly string[] WaitLabels =
        ["手动让行", "咏唱", "技能队列", "动作锁或选地", "防御", "等回执", "软目标", "受控", "Wrath 未就绪",
         "临时目标占用", "临时目标变化", "Wrath 主动暂停", "单体键无推荐", "无合适敌人", "视线遮挡", "超距",
         "有效范围或转向", "公共冷却", "技能检查", "其他", "无可伤害目标", "附近敌人超距", "骑乘", "角色或接口未就绪",
         "召唤师移动中等待读条", "等其他技能回执"];
    private readonly Dictionary<uint, int> codes = [];
    private uint previousAction;
    private ulong previousEnemy;
    private long previousAt;
    internal int Recommendations { get; private set; }
    internal int Switches { get; private set; }
    internal int Retargets { get; private set; }
    internal int Reranks, Rescued, FailedInputs, IconChanges, FilteredIcons, AlternateProbes, AutoPriority;
    internal int VirtualReturns;
    internal int PvePresets, PveAdjustments, PveInputs, PveRecovered, InvalidPlans;
    internal bool IconSeen;
    internal int Count(RotationCheck reason) => waits[(int)reason];

    internal void Wait(RotationCheck reason, uint code = 0)
    {
        hasChecks = true;
        ++waits[(int)reason];
        if (code > 0) codes[code] = codes.GetValueOrDefault(code) + 1;
    }

    internal static RotationCheck Selection(uint code, bool obstructed, bool immune = false, bool distant = false) => code switch
    {
        562 => RotationCheck.Obstructed,
        565 when obstructed => RotationCheck.Obstructed,
        565 => RotationCheck.Turn,
        566 => RotationCheck.OutOfRange,
        _ when obstructed => RotationCheck.Obstructed,
        0 when immune => RotationCheck.Immune,
        0 when distant => RotationCheck.Distant,
        0 => RotationCheck.NoEnemy,
        _ => RotationCheck.Skill,
    };

    // Only compare the first valid ST recommendation of successive automatic
    // polls. Never log the object ID or count a second pass as a new tick.
    internal void Recommend(long now, uint action, ulong enemy)
    {
        hasChecks = true;
        ++Recommendations;
        if (previousAction != 0 && now - previousAt is >= 0 and <= 500)
        {
            if (action != previousAction) ++Switches;
            if (enemy != previousEnemy) ++Retargets;
        }
        (previousAt, previousAction, previousEnemy) = (now, action, enemy);
    }

    internal string RotationText()
    {
        var items = new List<string>();
        for (int i = 0; i < waits.Length; ++i)
            if (waits[i] > 0) items.Add($"{WaitLabels[i]} {waits[i]}");
        var detail = codes.Count == 0 ? "" : "。常见返回码 " +
            string.Join("、", codes.OrderByDescending(x => x.Value).Take(5).Select(x => $"{x.Key}×{x.Value}"));
        var icons = !IconSeen ? "" : $"。单体键图标变化 {IconChanges}，过滤 {FilteredIcons}";
        return $"循环等待检查　{(items.Count == 0 ? "无" : string.Join("、", items))}{detail}" +
            Environment.NewLine + $"自动单体推荐 {Recommendations} 次，半秒内换技能 {Switches}、换目标 {Retargets}，" +
            $"换技能探测找到目标 {AlternateProbes}、轮内改选 {Reranks}、恢复方案 {Rescued}。外部请求未受理 {FailedInputs}，连按让自动优先 {AutoPriority}，技能变换返回虚拟键 {VirtualReturns}{icons}" +
            Environment.NewLine + $"跨模式检查　PvE 推荐 {PvePresets}、变换 {PveAdjustments}、拦截外部输入 {PveInputs}、选技恢复 {PveRecovered}、拦截无效自动方案 {InvalidPlans}" + Mount.Summary;
    }
    internal int Count(ElixirCheck reason) => checks[(int)reason];

    internal void SampleGauge(long now, int units, int capacity, bool mounted = false)
    {
        if (capacity <= 0 || units < 0 || units > capacity)
        {
            full = false;
            return;
        }
        if (full && now - lastGauge is > 0 and <= 1500 && capacity == Capacity)
        {
            FullMs += now - lastGauge;
            if (wasMounted) MountedFullMs += now - lastGauge;
        }
        wasMounted = mounted;
        if (Capacity == 0 || (long)units * Capacity > (long)Peak * capacity)
            (Peak, Capacity) = (units, capacity);
        lastGauge = now;
        full = units == capacity;
    }

    internal void Observe(ElixirCheck reason, long restMs = 0)
    {
        hasChecks = true;
        ++checks[(int)reason];
        BestRestMs = Math.Max(BestRestMs, restMs);
    }

    internal string GaugeText => Capacity == 0 ? "极限槽未采集" :
        $"极限槽最高 {Peak}/{Capacity}，{(Peak == Capacity ? $"累计满槽约 {FullMs / 1000d:F1} 秒" : "未满槽")}" +
        (MountedFullMs > 0 ? $"（其中骑乘约 {MountedFullMs / 1000d:F1} 秒）" : "");

    internal string ElixirText()
    {
        var parts = new List<string>(checks.Length);
        for (int i = 0; i < checks.Length; ++i)
            if (checks[i] > 0) parts.Add($"{Labels[i]} {checks[i]}");
        return parts.Count == 0 ? "军用圣灵药未检查" :
            $"军用圣灵药　需要恢复时最长连续安全站定 {BestRestMs / 1000d:F3} 秒。各项检查次数　{string.Join("、", parts)}";
    }
}
