namespace LocalToolkit.WinMan;

/// <summary>
/// 拖成员窗口右下角时，把尺寸变化折算成组合应该变成的宽高。
/// 刻意不引用 ImGui：输入是「组合当前宽高、顶部条高、成员窗口实际宽高」，输出新的组合宽高。
/// 上限下限都放在这里，方便在游戏外测。
/// </summary>
internal static class ResizeAbsorb
{
    /// <summary>
    /// 组合允许的最小宽度。1.3.5 的教训：下限设 160 会把宽度锁死，越拖越小。
    /// 320 能放下标题栏按钮和四五个标签。
    /// </summary>
    public const float MinWidth = 320f;

    /// <summary>组合允许的最小总高度（含顶部条）。240 保证内容区至少 168 像素，不会缩成一条缝。</summary>
    public const float MinHeight = 240f;

    /// <summary>小于这个变化量当作抖动，不吸收，避免每帧微调引起布局抖动。</summary>
    public const float Threshold = 1.5f;

    /// <summary>
    /// 成员窗口的高度对应「组合高度减顶部条高」。宽度一一对应。
    /// 返回 false 表示变化在阈值内、不需要改组合。
    /// </summary>
    public static bool TryCompute(float boundsWidth, float boundsHeight, float stripHeight,
        float actualWidth, float actualHeight, out float newWidth, out float newHeight)
    {
        newWidth = boundsWidth;
        newHeight = boundsHeight;
        var widthDelta = actualWidth - boundsWidth;
        var heightDelta = actualHeight - Math.Max(24f, boundsHeight - stripHeight);
        if (Math.Abs(widthDelta) <= Threshold && Math.Abs(heightDelta) <= Threshold) return false;
        newWidth = Math.Max(MinWidth, boundsWidth + widthDelta);
        newHeight = Math.Max(MinHeight, boundsHeight + heightDelta);
        return true;
    }
}
