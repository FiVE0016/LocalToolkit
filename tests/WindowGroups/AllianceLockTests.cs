using System.Reflection;

internal static unsafe partial class Program
{
    static void TestAllianceLock()
    {
        const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
        var mode = kit.GetType("LocalToolkit.TargetPriorityAdapters", true)!
            .GetMethod("ResolveSelectionMode", methods)!
            .CreateDelegate<Func<ulong, bool, bool, (bool ManualDps, bool ManualHealer)>>();
        Check(mode(42, false, true) == (true, false), "alliance enemy lock controls damage only");
        Check(mode(42, false, false) == (true, true), "ordinary manual lock remains unchanged");
        Check(mode(42, true, true) == (false, true), "manual friendly selection takes precedence");
        Check(mode(0, false, true) == (false, false), "released enemy lock leaves no damage lease");

        var predicate = kit.GetType("LocalToolkit.PartySupport", true)!.GetMethod("IsLockedEnemy", methods)!;
        var battle = predicate.GetParameters()[2].ParameterType;
        var flags = battle.Assembly.GetType("Dalamud.Game.ClientState.Objects.Enums.StatusFlags", true)!;
        ulong target = 42;
        var hostile = true;
        var dead = false;
        var selected = RestoreProxy.CreateService(battle, (name, _) => name switch
        {
            "get_Address" => (nint)1, "get_IsTargetable" => true, "get_CurrentHp" => 100u,
            "get_IsDead" => dead, "get_GameObjectId" => target,
            "get_StatusFlags" => Enum.Parse(flags, hostile ? "Hostile" : "PartyMember"), _ => null
        });
        bool Enemy(ulong current) => (bool)predicate.Invoke(null, [42ul, current, selected])!;
        Check(Enemy(42), "visible living enemy with a matching manual lock");
        Check(!Enemy(0) && !Enemy(43), "loaned or changed lock cannot enable alliance exception");
        hostile = false;
        Check(!Enemy(42), "manual ally selection reserves healing");
        hostile = true;
        dead = true;
        Check(!Enemy(42), "dead enemy releases the exception");
        dead = false;
        target = 43;
        Check(!Enemy(42), "a stale visible target cannot unlock healing");
    }
}
