using System.Runtime.CompilerServices;

namespace LocalToolkit.WinMan;

// 一个窗口管理会话一份。编号不来自标题或配置，不随布局保存。
internal sealed class WindowDiagnosticIds
{
    private sealed record Label(string Text);
    private readonly ConditionalWeakTable<object, Label> labels = new();
    private int nextLabel;

    // 框架和绘制回调都能记录同一成员，改名、排序及重建 ImGui 窗口不影响其编号。
    public string LabelFor(object owner) => labels.GetValue(owner, NewLabel).Text;

    private Label NewLabel(object owner) =>
        new($"{(owner is ManagedGroup ? "组合" : "成员")}#{Interlocked.Increment(ref nextLabel)}");

    // 原始 ImGui ID 可能由标题散列得出。此表仅由渲染线程在实际采样时使用。
    private readonly Dictionary<uint, int> imGuiIds = new();
    public int ImGuiId(uint id)
    {
        if (id == 0) return 0;
        if (!imGuiIds.TryGetValue(id, out var number)) imGuiIds[id] = number = imGuiIds.Count + 1;
        return number;
    }
}
