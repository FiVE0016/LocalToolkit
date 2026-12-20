using System.Reflection;

internal static unsafe partial class Program
{
    private delegate bool KeepTarget(uint spell, ulong requested, ref ulong resolved);
    static void TestAllianceReceipts()
    {
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var guard = kit.GetType("LocalToolkit.WrathTankTargetAdapter", true)!
            .GetMethod("KeepWrathTwoEnemyAttack", statics)!.CreateDelegate<KeepTarget>();
        var scope = kit.GetType("LocalToolkit.PartySupport", true)!.GetField("allianceRequest", statics)!;
        ulong changed = 1;
        try
        {
            scope.SetValue(null, (135u, 20ul, long.MaxValue));
            Check(!guard(135, 20, ref changed) && changed == 20, "do not redirect an alliance Cure II back to self");
            changed = 1;
            Check(guard(135, 21, ref changed) && changed == 1 && guard(120, 20, ref changed),
                "unrelated targets and spells retain Wrath redirects");
            scope.SetValue(null, (135u, 20ul, Environment.TickCount64 + 650));
            Check(!guard(135, 20, ref changed) && changed == 20, "preserve alliance recipient during queue replay");
            changed = 1;
            scope.SetValue(null, (135u, 20ul, Environment.TickCount64 - 1));
            Check(guard(135, 20, ref changed) && changed == 1, "old requests never capture later heal routing");
        }
        finally { scope.SetValue(null, null); }
        var type = kit.GetType("LocalToolkit.AllianceHealReceipts", true)!;
        var receipts = Activator.CreateInstance(type, nonPublic: true)!;
        var submit = type.GetMethod("Submit", B)!.CreateDelegate<Action<long, uint, uint, uint, uint>>(receipts);
        var receive = type.GetMethod("Receive", B)!.CreateDelegate<Func<long, uint, uint, uint, uint, bool>>(receipts);
        var follow = type.GetMethod("ContinueHealing", B)!.CreateDelegate<Func<long, uint, uint, bool, bool>>(receipts);
        int Submitted() => (int)Read(receipts, "Submitted")!;
        int Confirmed() => (int)Read(receipts, "Confirmed")!;
        const uint caster = 1, spell = 135, target = 20, other = 21;

        Check(Submitted() == 0 && Confirmed() == 0 && !receive(900, caster, spell, target, 7),
            "a heal without a toolkit submission cannot increment receipt counts");
        submit(1000, caster, spell, target, 7);
        Check(!follow(1050, caster, target, true), "unconfirmed requests cannot authorize follow-up healing");
        Check(Submitted() == 1 && Confirmed() == 0, "submitting an alliance heal is not a confirmation");
        Check(!receive(1100, 2, spell, target, 7), "reject a different healer");
        Check(!receive(1200, caster, 120, target, 7), "reject a different spell");
        Check(!receive(1300, caster, spell, other, 7), "reject a different recipient");
        Check(!receive(1400, caster, spell, target, 8) && !receive(1500, caster, spell, target, 0),
            "known request sequence requires an exact receipt sequence");
        Check(Confirmed() == 0 && receive(1600, caster, spell, target, 7) && Confirmed() == 1,
            "unrelated receipts do not consume the matching submission");
        Check(follow(1600, caster, target, true) && !follow(1600, caster, other, true),
            "only the confirmed injured recipient qualifies for a follow-up");
        Check(!follow(1610, caster, target, false) && !follow(1620, caster, target, true),
            "topping off ends when the recipient reaches full health");
        Check(!receive(1700, caster, spell, target, 7) && Confirmed() == 1,
            "a repeated receipt cannot confirm the same heal twice");

        submit(2000, caster, spell, target, 0);
        Check(!receive(2100, caster, spell, target, 0), "a queued request requires a nonzero receipt sequence");
        Check(!receive(2200, 2, spell, target, 9) && !receive(2300, caster, 120, target, 9) &&
            !receive(2400, caster, spell, other, 9), "queued requests still require caster, spell and recipient");
        Check(receive(2500, caster, spell, target, 9) && !receive(2600, caster, spell, target, 9) &&
            Submitted() == 2 && Confirmed() == 2, "a queued request can be confirmed exactly once");

        submit(3000, caster, spell, target, 10);
        Check(!receive(8001, caster, spell, target, 10) && Submitted() == 3 && Confirmed() == 2,
            "an effect after five seconds cannot confirm the expired request");
        submit(9000, caster, spell, target, 11);
        submit(9100, caster, spell, other, 12);
        Check(receive(9200, caster, spell, other, 12) && receive(9300, caster, spell, target, 11),
            "two pending alliance heals can resolve in reverse order");
        Check(Submitted() == 5 && Confirmed() == 4, "expired and duplicate receipts never inflate confirmed heals");

        submit(10000, caster, spell, target, 0);
        submit(10100, caster, spell, target, 13);
        Check(receive(10200, caster, spell, target, 13) && !receive(10300, caster, spell, target, 13) &&
            receive(10400, caster, spell, target, 14) && Submitted() == 7 && Confirmed() == 6,
            "prefer exact sequence over an earlier queued match and preserve it through a duplicate receipt");
        Check(follow(25400, caster, target, true) && !follow(25401, caster, target, true),
            "a fresh matched effect extends the follow-up window by fifteen seconds");
    }
}
