using System.Reflection;
using Dalamud.Plugin;

namespace LocalToolkit.WinMan;

internal interface IRenderDispatcher
{
    void MarkRenderThread();
    Task Run(Action action);
}

internal sealed class RenderDispatcher : IRenderDispatcher
{
    private readonly object manager;
    private readonly MethodInfo queue;
    private int renderThread;

    public RenderDispatcher(IDalamudPluginInterface pluginInterface)
    {
        // Version-gated, read-only access to the shipped render dispatcher prevents off-thread ImGui cleanup.
        var builder = pluginInterface.UiBuilder;
        var field = builder.GetType().GetField("interfaceManager", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new NotSupportedException("找不到本版本的渲染调度入口。");
        manager = field.GetValue(builder) ?? throw new NotSupportedException("渲染服务尚未准备好。");
        queue = manager.GetType().GetMethod("RunBeforeImGuiRender", [typeof(Action)])
            ?? throw new NotSupportedException("找不到本版本的渲染任务入口。");
    }

    public void MarkRenderThread() => renderThread = Environment.CurrentManagedThreadId;

    public Task Run(Action action)
    {
        if (Environment.CurrentManagedThreadId == renderThread) { action(); return Task.CompletedTask; }
        // The queue's Action roots the controller/delegate until hook removal has completed, even during plugin unload.
        return (Task)(queue.Invoke(manager, [action]) ?? throw new InvalidOperationException("无法提交窗口清理任务。"));
    }
}
