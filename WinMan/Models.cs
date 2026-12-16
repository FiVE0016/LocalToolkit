using Dalamud.Configuration;
using Newtonsoft.Json;
using LocalToolkit.WinMan.Core;

namespace LocalToolkit.WinMan;

public sealed class Configuration
{
    internal const int CurrentVersion = 2;
    public int Version { get; set; } = 1;
    public bool ShiftToDock { get; set; } = true;
    public bool SeparateViewports { get; set; } = true;
    public bool MultiMonitorPerformance { get; set; }
    [JsonIgnore] internal bool ForceSeparateWindows => SeparateViewports && !MultiMonitorPerformance;
    public bool ResizeFromEdges { get; set; } = true;
    public bool RefreshMonitors { get; set; } = true;
    public bool GuardResizeFeedback { get; set; } = true;
    /// <summary>拖成员窗口右下角时，把尺寸变化同步到组合大小。默认开启；关掉后右下角缩放会被每帧写回原尺寸。</summary>
    public bool AbsorbMemberResize { get; set; } = true;
    public bool SnapOnRelease { get; set; }
    public float SnapDistance { get; set; } = 10;
    public bool HideToCorner { get; set; }
    public bool CornerButtonHoverOnly { get; set; }
    public ExpandButtonCorner ExpandCorner { get; set; } = ExpandButtonCorner.TopRight;
    public bool LogFrameStats { get; set; }
    public bool ConfirmGroupClose { get; set; }
    public List<ManagedGroup> Groups { get; set; } = [];
}

public sealed class ManagedGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "窗口组合";
    public bool Open { get; set; } = true;
    public bool Collapsed { get; set; }
    public ScreenRect Bounds { get; set; } = new(150, 150, 760, 580);
    public GroupWindowMode WindowMode { get; set; }
    public ScreenRect? RestoreBounds { get; set; }
    public bool RestoreCollapsed { get; set; }
    public uint DockId { get; set; }
    public List<ManagedMember> Members { get; set; } = [];
    /// <summary>当前显示在组合里的成员窗口 ID。0 表示未选定。</summary>
    public uint SelectedMemberId { get; set; }
    /// <summary>
    /// 用户手动拖动过选项卡顺序后置为 true：之后保持手动顺序，不再按字母自动重排。
    /// 点「恢复默认排序」会清掉此标记并按字母重排。
    /// </summary>
    public bool ManualOrder { get; set; }
    [JsonIgnore] public bool Initialized { get; set; }
    [JsonIgnore] internal bool CornerButtonVisible { get; set; }
    [JsonIgnore] public bool PendingRecover { get; set; }
    [JsonIgnore] public bool? PendingCollapse { get; set; }
    [JsonIgnore] public ScreenRect? PendingBounds { get; set; }
    [JsonIgnore] public bool WasMoving { get; set; }
    [JsonIgnore] public DateTime LastGeometryChange { get; set; }
    [JsonIgnore] public bool Dirty { get; set; }
    /// <summary>重建停靠节点前记住当前选中的选项卡，重建后恢复焦点，避免每次都跳回第一个。</summary>
    [JsonIgnore] public string? PendingFocus { get; set; }
    /// <summary>
    /// 组合顶部条的实际高度（像素）。组合窗口只占顶部这一条，成员窗口排在它下方；
    /// 第一帧用估算值，之后按实测修正。不写进配置，每次启动重新测。
    /// </summary>
    [JsonIgnore] public float StripHeight { get; set; }
    /// <summary>成员最小尺寸撑大组合前的连续帧计数，达到 2 帧才放大，滤掉单帧毛刺。</summary>
    [JsonIgnore] public int GrowPendingFrames { get; set; }
    /// <summary>上次尝试放大组合的时间，放大后静默一小段时间，避免和守卫、用户拖动互相拉扯。</summary>
    [JsonIgnore] public DateTime LastGrowAt { get; set; }
    public string NativeName => $"{Title}###LocalToolkit.WinMan.Host.{Id}";
}

public enum GroupWindowMode { Normal, Maximized, Fullscreen }
public enum ExpandButtonCorner { TopLeft, BottomLeft, TopRight, BottomRight }

public sealed class ManagedMember
{
    public uint WindowId { get; set; }
    public string NativeName { get; set; } = string.Empty;
    public uint OriginalDockId { get; set; }
    public uint OriginalDockFlags { get; set; }
    public short OriginalDockOrder { get; set; }
    public ScreenRect OriginalBounds { get; set; }
    public bool OriginalCollapsed { get; set; }
    public ScreenRect OriginalDockBounds { get; set; }
    // V1 stored visibility, which did not distinguish an inactive tab from a closed window.
    public bool RestoreOnStartup { get; set; } = true;
    // 常用只影响下一次游戏启动，不代替当前的开关状态。
    public bool Favorite { get; set; }
    [JsonIgnore] internal bool FavoritePending { get; set; }
    [JsonIgnore] internal bool NeedsRestore => !HasRendered && (RestoreOnStartup || FavoritePending);
    /// <summary>
    /// 窗口所属插件的 InternalName。导入时确定；汉化后窗口标题是中文，
    /// 靠标题反查插件会失败，所以这里直接记下来，恢复时不再猜。
    /// </summary>
    public string OwnerInternalName { get; set; } = string.Empty;
    [JsonIgnore] public bool Attached { get; set; }
    [JsonIgnore] internal volatile bool HasRendered;
    private int missedRenderFrames;
    private int lastMissingFrame;
    private double missingSince;
    [JsonIgnore] public int UndockedFrames { get; set; }
    /// <summary>已经记过「找不到窗口」的日志，避免每帧刷屏。</summary>
    [JsonIgnore] public bool MissingLogged { get; set; }

    internal bool ObserveRender(bool wasRecentlyRendered, int frame, double now)
    {
        if (wasRecentlyRendered)
        {
            HasRendered = true;
            FavoritePending = false;
            missedRenderFrames = 0;
        }
        else
        {
            if (!RestoreOnStartup || !HasRendered) return false;
            // 高帧率下退出前短暂停画就能跨过 6 帧。全局隐藏、登出等中断后重新计时。
            if (missedRenderFrames == 0 || frame != lastMissingFrame + 1)
            {
                missedRenderFrames = 0;
                missingSince = now;
            }
            lastMissingFrame = frame;
            if (++missedRenderFrames < 6 || now - missingSince < 0.3) return false;
        }

        if (RestoreOnStartup == wasRecentlyRendered) return false;
        RestoreOnStartup = wasRecentlyRendered;
        return true;
    }
}

public sealed record WindowCandidate(uint Id, string Name, string Title, int Tabs);
