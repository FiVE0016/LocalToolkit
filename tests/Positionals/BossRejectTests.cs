using System.Reflection;

// Only the packaged CLR event and its value types are instantiated. No live plugin or game is needed.
internal static class BossRejectTests
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private static Action<T> Receiver<T>(List<object> replies) => reply => replies.Add(reply!);

    internal static void Run(Assembly boss, Assembly toolkit, Action<bool, string> check)
    {
        Type B(string name) => boss.GetType("BossMod." + name, true)!;
        var observer = toolkit.GetType("LocalToolkit.PvpRejectObserver", true)!;
        var supports = observer.GetMethod("Supports", Static)!.CreateDelegate<Func<AssemblyName, bool>>();
        foreach (var revision in new[] { 24, 25, 26, 27, 28, 29, 30 })
            check(supports(new("BossMod") { Version = new(7, 5, 8, revision) }) == (revision is 25 or 26 or 29),
                "rejection observer version " + revision);
        check(!supports(new("BossModReborn") { Version = new(7, 5, 8, 26) }), "other assembly");
        if (!supports(boss.GetName())) return;

        var manager = B("BossModuleMainWindow").GetField("_mgr", BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType;
        var world = manager.GetField("WorldState")!.FieldType;
        var client = world.GetField("Client")!.FieldType;
        var reject = client.GetField("ActionRejected")!.FieldType;
        var op = B("ClientState+OpActionReject");
        check(reject == B("Event`1").MakeGenericType(op), "BossMod rejection event source");
        var source = Activator.CreateInstance(reject)!;
        var replies = new List<object>();
        var reply = toolkit.GetType("LocalToolkit.PvpMatchStats+Reply", true)!;
        var callback = typeof(BossRejectTests).GetMethod(nameof(Receiver), Static)!.MakeGenericMethod(reply)
            .Invoke(null, [replies]);
        IDisposable? Subscribe(object value) => (IDisposable?)observer.GetMethod("Subscribe", Static)!
            .Invoke(null, [value, callback]);
        void Fire(uint error)
        {
            var action = Activator.CreateInstance(B("ActionID"), [0x01000000u | 29402u]);
            var data = Activator.CreateInstance(B("ClientActionReject"), [action, 123456u, 0f, 1.5f, error]);
            reject.GetMethod("Fire")!.Invoke(source, [Activator.CreateInstance(op, [data])]);
        }
        check(Subscribe(new object()) == null, "reject unrelated source");
        check(Subscribe(Activator.CreateInstance(B("Event`1").MakeGenericType(typeof(int)))!) == null,
            "reject different payload");
        using (var subscription = Subscribe(source))
        {
            check(subscription != null, "real event subscription");
            Fire(0);
            check(replies.Count == 0, "zero message ID ignored");
            Fire(579);
            uint Read(string key) => (uint)reply.GetProperty(key)!.GetValue(replies[0])!;
            check(replies.Count == 1 && Read("Action") == 29402 && Read("Sequence") == 123456 && Read("Error") == 579,
                "action, sequence and rejection code");
        }
        Fire(579);
        check(replies.Count == 1 && reject.GetMethod("HaveSubscribers")!.Invoke(source, null) is false,
            "detach and stop callbacks");
        using var rebound = Subscribe(source);
        Fire(562);
        check(replies.Count == 2, "single callback after reattach");
    }
}
