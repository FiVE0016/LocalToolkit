namespace LocalToolkit.WinMan;

/// <summary>标签栏上一个标签的屏幕矩形，单位是像素。只用于命中判断，不参与窗口布局，也不写进配置。</summary>
internal readonly record struct TabRect(float MinX, float MinY, float MaxX, float MaxY)
{
    public float CenterX => (MinX + MaxX) * 0.5f;
    public float CenterY => (MinY + MaxY) * 0.5f;
    public bool Contains(float x, float y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
}

/// <summary>
/// 标签栏拖动排序的状态机。
/// 刻意不引用 ImGui、不引用游戏：每帧只喂入鼠标状态和各标签的矩形，
/// 松手时返回一次「把第 from 个成员移到第 to 个位置」的请求，由调用方执行。
/// 拖动过程中不交换任何元素，所以不可能出现「按下后每帧挪一格、一按就滑到最右」。
/// </summary>
internal sealed class TabDragController
{
    public const int None = -1;

    /// <summary>是否正处在一次拖动中。</summary>
    public bool Active { get; private set; }

    /// <summary>拖动起点（按下时命中的标签序号），未拖动时为 None。</summary>
    public int SourceIndex { get; private set; } = None;

    /// <summary>拖动中鼠标当前落在的标签序号，用于画落点提示，未拖动时为 None。</summary>
    public int TargetIndex { get; private set; } = None;

    /// <summary>在某个标签上按下，开始一次拖动。已经处于拖动中时忽略。</summary>
    public bool Begin(int index)
    {
        if (index < 0 || Active) return false;
        Active = true;
        SourceIndex = index;
        TargetIndex = index;
        return true;
    }

    /// <summary>拖动中更新落点。鼠标落在标签上就取该标签，落在标签行之外就取水平距离最近的那个。</summary>
    public void Track(float x, float y, IReadOnlyList<TabRect> rects)
    {
        if (!Active || rects.Count == 0) return;
        var hit = HitTest(x, y, rects);
        TargetIndex = hit != None ? hit : Nearest(x, y, rects);
    }

    /// <summary>松手。返回需要提交的移动；不需要移动时返回 (None, None)。调用后状态复位。</summary>
    public (int From, int To) End()
    {
        var from = SourceIndex;
        var to = TargetIndex;
        Reset();
        if (from == None || to == None || from == to) return (None, None);
        return (from, to);
    }

    /// <summary>放弃当前拖动，不产生任何移动。</summary>
    public void Reset()
    {
        Active = false;
        SourceIndex = None;
        TargetIndex = None;
    }

    /// <summary>命中测试：返回鼠标坐标落在哪个标签的矩形内。</summary>
    public static int HitTest(float x, float y, IReadOnlyList<TabRect> rects)
    {
        for (var i = 0; i < rects.Count; i++)
        {
            if (rects[i].Contains(x, y)) return i;
        }
        return None;
    }

    /// <summary>按标签中心找最近的落点，支持多行标签。</summary>
    private static int Nearest(float x, float y, IReadOnlyList<TabRect> rects)
    {
        var best = None;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < rects.Count; i++)
        {
            var dx = rects[i].CenterX - x;
            var dy = rects[i].CenterY - y;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// 把第 from 个元素移到「第 to 个元素当前所站的位置」，其余元素依次让位。
    /// 例：[A,B,C,D] 从 0 移到 2 得到 [B,C,A,D]；从 3 移到 0 得到 [D,A,B,C]。
    /// 越界、同位置、空列表都直接忽略，不抛异常。
    /// </summary>
    public static void MoveItem<T>(List<T> list, int from, int to)
    {
        if (from < 0 || to < 0 || from >= list.Count || to >= list.Count || from == to) return;
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }
}
