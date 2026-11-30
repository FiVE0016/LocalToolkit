namespace LocalToolkit.WinMan;

/// <summary>
/// 设置页「选项卡顺序」列表的拖动排序状态机（纵向）。
/// 与标签栏同一套规则，只是按 Y 坐标判断落点：
/// 拖动过程中不交换任何行，松手时移动一次，所以不会「一拖滑到底」，也不会一次只挪一格。
/// </summary>
internal sealed class ListDragController
{
    public const int None = -1;

    public bool Active { get; private set; }
    public int SourceIndex { get; private set; } = None;
    public int TargetIndex { get; private set; } = None;

    public bool Begin(int index)
    {
        if (index < 0 || Active) return false;
        Active = true;
        SourceIndex = index;
        TargetIndex = index;
        return true;
    }

    /// <summary>拖动中更新落点；鼠标拖出列表范围时按行中心取最近的一行。</summary>
    public void Track(float x, float y, IReadOnlyList<TabRect> rects)
    {
        if (!Active || rects.Count == 0) return;
        var hit = HitTest(x, y, rects);
        TargetIndex = hit != None ? hit : Nearest(y, rects);
    }

    /// <summary>松手。返回需要提交的移动；不需要移动时返回 (None, None)。</summary>
    public (int From, int To) End()
    {
        var from = SourceIndex;
        var to = TargetIndex;
        Reset();
        if (from == None || to == None || from == to) return (None, None);
        return (from, to);
    }

    public void Reset()
    {
        Active = false;
        SourceIndex = None;
        TargetIndex = None;
    }

    public static int HitTest(float x, float y, IReadOnlyList<TabRect> rects)
    {
        for (var i = 0; i < rects.Count; i++)
        {
            if (rects[i].Contains(x, y)) return i;
        }
        return None;
    }

    /// <summary>按行中心的纵向距离找最近的项。</summary>
    public static int Nearest(float y, IReadOnlyList<TabRect> rects)
    {
        var best = None;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < rects.Count; i++)
        {
            var distance = Math.Abs(rects[i].CenterY - y);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    /// <summary>移动语义与标签栏一致：把第 from 项移到第 to 项当前所在的位置。</summary>
    public static void MoveItem<T>(List<T> list, int from, int to) => TabDragController.MoveItem(list, from, to);
}
