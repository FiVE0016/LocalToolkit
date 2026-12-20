using System.Reflection;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace LocalToolkit;

// Optional, read-only subscription to the same client rejection events as the
// replay. No dependency on BossMod at build time and no new native hook.
internal sealed class PvpRejectObserver(IDalamudPluginInterface pi, Action<PvpMatchStats.Reply> receive) : IDisposable
{
    private Assembly? assembly;
    private IDisposable? subscription;
    private long nextCheck;
    internal bool Bound => subscription != null;

    internal static bool Supports(AssemblyName name) => name.Name == "BossMod" &&
        name.Version is { Major: 7, Minor: 5, Build: 8, Revision: 25 or 26 or 29 };

    internal void Refresh(long now)
    {
        if (now < nextCheck) return;
        nextCheck = now + 5000;
        if (assembly != null && pi.GetPlugin(assembly) is { IsLoaded: true }) return;
        Dispose();
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!Supports(a.GetName()) ||
                pi.GetPlugin(a) is not { IsLoaded: true } ||
                a.GetType("BossMod.Service")?.GetField("WindowSystem")?.GetValue(null) is not IWindowSystem windows)
                continue;
            var radar = windows.Windows.FirstOrDefault(w => w.GetType() == a.GetType("BossMod.BossModuleMainWindow"));
            var manager = radar?.GetType().GetField("_mgr", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(radar);
            var world = manager?.GetType().GetField("WorldState")?.GetValue(manager);
            var client = world?.GetType().GetField("Client")?.GetValue(world);
            var rejected = client?.GetType().GetField("ActionRejected")?.GetValue(client);
            if (rejected == null || rejected.GetType().Assembly != a || Subscribe(rejected, receive) is not { } bound)
                continue;
            subscription = bound;
            assembly = a;
            return;
        }
    }

    internal static IDisposable? Subscribe(object source, Action<PvpMatchStats.Reply> receive)
    {
        var type = source.GetType();
        var boss = type.Assembly;
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public;
        if (!Supports(boss.GetName()) || !type.IsGenericType ||
            type.GetGenericTypeDefinition() != boss.GetType("BossMod.Event`1") ||
            type.GetGenericArguments() is not [var op] || op != boss.GetType("BossMod.ClientState+OpActionReject") ||
            op.GetProperty("Value", instance) is not { CanRead: true } value ||
            value.PropertyType != boss.GetType("BossMod.ClientActionReject") ||
            value.PropertyType.GetProperty("Action", instance) is not { CanRead: true } action ||
            action.PropertyType != boss.GetType("BossMod.ActionID") ||
            action.PropertyType.GetProperty("ID", instance) is not { CanRead: true } id || id.PropertyType != typeof(uint) ||
            value.PropertyType.GetProperty("SourceSequence", instance) is not { CanRead: true } seq || seq.PropertyType != typeof(uint) ||
            value.PropertyType.GetProperty("LogMessageID", instance) is not { CanRead: true } error || error.PropertyType != typeof(uint))
            return null;
        var handlerType = typeof(Action<>).MakeGenericType(op);
        var subscribe = type.GetMethod("Subscribe", instance, [handlerType]);
        if (subscribe == null || !typeof(IDisposable).IsAssignableFrom(subscribe.ReturnType)) return null;
        Action<object> onReject = entry =>
        {
            try
            {
                var r = value.GetValue(entry);
                if (error.GetValue(r) is uint code && code != 0)
                    receive(new(Environment.TickCount64, (uint)id.GetValue(action.GetValue(r))!, (uint)seq.GetValue(r)!, code));
            }
            catch (Exception) { /* A diagnostic must never interrupt BossMod's event dispatch. */ }
        };
        var handler = onReject.Method.CreateDelegate(handlerType, onReject.Target);
        return subscribe.Invoke(source, [handler]) as IDisposable;
    }

    public void Dispose()
    {
        var previous = subscription;
        subscription = null;
        assembly = null;
        previous?.Dispose();
    }
}
