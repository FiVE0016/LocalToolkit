using System.Reflection;

internal static unsafe partial class Program
{
    private delegate void ReceivePveDamage(long now, uint action, uint sequence, ulong primary,
        ReadOnlySpan<(ulong Id, int Damage)> hits);

    static void TestPveAttackReceipts()
    {
        var type = kit.GetType("LocalToolkit.PveAttackReceipts", true)!;
        var ledger = Activator.CreateInstance(type, nonPublic: true)!;
        var bind = type.GetMethod("SetPlayer", B)!.CreateDelegate<Action<uint>>(ledger);
        var watch = type.GetMethod("Watch", B)!.CreateDelegate<Func<uint, object?>>(ledger);
        var target = type.GetMethod("RecentTarget", B)!.CreateDelegate<Func<long, ulong>>(ledger);
        var clear = type.GetMethod("ClearTarget", B)!.CreateDelegate<Action>(ledger);
        var decode = type.GetMethod("DamageValue", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<byte, byte, ushort, byte, int>>();
        int Hits() => (int)Read(ledger, "Hits")!;
        long Damage() => (long)Read(ledger, "Damage")!;
        Check(watch(1) == null && watch(0) == null, "disabled PvE auto-attacks ignore all sources");
        bind(1);
        var session = watch(1)!;
        var receive = session.GetType().GetMethod("Receive", B)!.CreateDelegate<ReceivePveDamage>(session);
        Check(watch(2) == null && watch(0) == null, "other players and pets cannot refresh auto-attack targeting");
        Check(decode(3, 0x40, 7, 1) == 65543 && decode(5, 0, 20, 1) == 20 && decode(6, 0, 30, 0) == 30,
            "damage uses 24-bit values only when extended, including blocked and parried hits");
        Check(decode(7, 0, 70, 0) == 0 && decode(4, 0, 70, 0) == 0 && decode(3, 0x80, 70, 0) == 0 &&
            decode(3, 0x20, 70, 0) == 0 && decode(3, 0x02, 70, 0) == 0, "exclude immune, heal and returned effects");
        receive(1000, 7, 11, 20, [(20, 0), (1, 500)]);
        receive(1001, 42, 12, 20, [(20, 0), (21, 500)]);
        Check(Hits() == 0 && Damage() == 0 && target(1001) == 0, "misses and splash damage cannot select a secondary");
        receive(1100, 42, 13, 20, [(21, 1000), (20, 1)]);
        receive(1150, 43, 14, 1, [(21, 100), (22, 100)]);
        receive(1200, 7, 15, 21, [(21, 65543)]);
        receive(1350, 8, 16, 21, [(21, 200)]);
        receive(1500, 7, 15, 21, [(21, 65543)]);
        bind(1);
        Check(Hits() == 2 && Damage() == 65743 && target(1500) == 20,
            "count distinct melee and ranged swings without retargeting the automatic rotation");
        receive(1550, 42, 13, 20, [(20, 100)]);
        Check(target(4600) == 20 && target(4601) == 0 && target(1099) == 0,
            "a duplicate skill cannot renew its 3500 ms lifetime or travel across a clock reset");
        receive(4700, 43, 17, 0, [(21, 100)]);
        Check(target(4700) == 21, "single damaged recipient is usable without an animation target");
        clear();
        Check(target(4700) == 0 && Hits() == 2 && Damage() == 65743, "clear skill target independently of swing totals");
        receive(4900, 7, 0, 20, [(20, 10)]);
        receive(4901, 7, 0, 20, [(20, 10)]);
        receive(7400, 7, 0, 20, [(20, 10)]);
        Check(Hits() == 4 && Damage() == 65763, "zero sequence swings are counted once per distinct hit");
        bind(0);
        Check(watch(1) == null && target(7500) == 0 && Hits() == 0 && Damage() == 0, "disabling releases all session state");
        bind(1);
        receive(8000, 7, 18, 20, [(20, 50)]);
        receive(8001, 43, 19, 20, [(20, 50)]);
        Check(Hits() == 0 && target(8001) == 0, "late receipts cannot contaminate a reused player ID");
    }
}
