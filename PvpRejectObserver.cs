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

    internal void Refresh(long now)
    {
        if (now < nextCheck) return;
        nextCheck = now + 5000;
        if (assembly != null && pi.GetPlugin(assembly) is { IsLoaded: true }) return;
        Dispose();
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = a.GetName();
            if (name.Name != "BossMod" || name.Version != new Version(7, 5, 8, 25) ||
                pi.GetPlugin(a) is not { IsLoaded: true } ||
                a.GetType("BossMod.Service")?.GetField("WindowSystem")?.GetValue(null) is not IWindowSystem windows)
                continue;
            var radar = windows.Windows.FirstOrDefault(w => w.GetType() == a.GetType("BossMod.BossModuleMainWindow"));
            var manager = radar?.GetType().GetField("_mgr", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(radar);
            var world = manager?.GetType().GetField("WorldState")?.GetValue(manager);
            var client = world?.GetType().GetField("Client")?.GetValue(world);
            var rejected = client?.GetType().GetField("ActionRejected")?.GetValue(client);
            if (rejected == null) return;
            subscription = Subscribe(rejected, receive);
            assembly = a;
            return;
        }
    }

    internal static IDisposable? Subscribe(object source, Action<PvpMatchStats.Reply> receive)
    {
        var type = source.GetType();
        var op = type.GetGenericArguments().Single();
        var value = op.GetProperty("Value")!;
        var result = value.PropertyType;
        var action = result.GetProperty("Action")!;
        var id = action.PropertyType.GetProperty("ID")!;
        var seq = result.GetProperty("SourceSequence")!;
        var error = result.GetProperty("LogMessageID")!;
        if (op.FullName != "BossMod.ClientState+OpActionReject" || id.PropertyType != typeof(uint) ||
            seq.PropertyType != typeof(uint) || error.PropertyType != typeof(uint)) return null;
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
        var handler = onReject.Method.CreateDelegate(typeof(Action<>).MakeGenericType(op), onReject.Target);
        return type.GetMethod("Subscribe")!.Invoke(source, [handler]) as IDisposable;
    }

    public void Dispose()
    {
        var previous = subscription;
        subscription = null;
        assembly = null;
        previous?.Dispose();
    }
}
