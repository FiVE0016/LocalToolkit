using System.Reflection;

internal static unsafe partial class Program
{
    static void TestAllianceHealing(Assembly dal)
    {
        var type = kit.GetType("LocalToolkit.PartySupport", true)!;
        var limits = kit.GetType("LocalToolkit.WrathAllianceHealing+Limits", true)!;
        var playerType = dal.GetType("Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter", true)!;
        var partyType = dal.GetType("Dalamud.Plugin.Services.IPartyList", true)!;
        var tableType = dal.GetType("Dalamud.Plugin.Services.IObjectTable", true)!;
        var memberType = partyType.GetProperty("Item")!.PropertyType;
        var flags = dal.GetType("Dalamud.Game.ClientState.Objects.Enums.StatusFlags", true)!;
        var hp = new uint[] { 1000, 1000, 1000, 250, 400, 500, 1000 };
        var max = new uint[] { 1000, 1000, 1000, 1000, 2000, 1000, 1000 };
        var dead = -1;
        var missing = -1;
        var mapped = -1;
        uint rosterHp = 0, rosterMax = 0;
        var hostile = -1;
        var blocked = -1;
        var players = Enumerable.Range(0, hp.Length).Select(i =>
            RestoreProxy.CreateService(playerType, (name, _) => name switch
            {
                "get_GameObjectId" => (ulong)i + 1, "get_EntityId" => (uint)i + 1, "get_Address" => (nint)1,
                "get_CurrentHp" => hp[i], "get_MaxHp" => max[i], "get_IsTargetable" => true, "get_IsDead" => i == dead,
                "get_StatusFlags" => Enum.Parse(flags, i == hostile ? "Hostile" : "AllianceMember"), _ => null
            })).ToArray();
        var slots = Enumerable.Range(0, hp.Length).Select(i =>
            RestoreProxy.CreateService(memberType, (name, _) => name switch
            {
                "get_EntityId" => (uint)i + 1, "get_GameObject" => i == missing ? null : players[i],
                "get_CurrentHP" => i == missing ? rosterHp : hp[i],
                "get_MaxHP" => i == missing ? rosterMax : max[i], _ => null
            })).ToArray();
        var scanned = 0;
        var party = RestoreProxy.CreateService(partyType, (name, args) => name switch
        {
            "get_Length" => 3, "get_Item" => slots[(int)args[0]!],
            "GetAllianceMemberAddress" => (nint)((int)args[0]! switch
            {
                0 => 1, 1 => 4, 2 => 5, 3 => 7, 15 => 6, _ => 0
            }),
            "CreateAllianceMemberReference" => slots[(int)(nint)args[0]! - 1],
            _ => null
        });
        var table = RestoreProxy.CreateService(tableType, (name, args) =>
            name == "SearchByEntityId" && mapped >= 0 && (uint)args[0]! == (uint)mapped + 1 ? players[mapped] : null);
        var config = Activator.CreateInstance(kit.GetType("LocalToolkit.Configuration", true)!)!;
        var prefs = kit.GetType("LocalToolkit.ToolboxPreferences", true)!.GetConstructors(B).Single()
            .Invoke([config, (Action<object>)(_ => { })]);
        var support = type.GetConstructors(B).Single().Invoke([prefs, null, null, null, table, null, party,
            null, null, null, null]);
        object? Select(int threshold, int single = 90)
        {
            scanned = 0;
            Func<object, bool> reachable = p => { scanned++; return Array.IndexOf(players, p) != blocked; };
            return type.GetMethod("SelectAllianceTarget", B)!.Invoke(support,
                [players[0], Activator.CreateInstance(limits, single, 95, 2, 0, 0.3f), threshold, reachable, null]);
        }
        Check(Select(50) == players[4], "pick the lowest percentage, not the smallest raw HP");
        Check(Select(19) == null && Select(20) == players[4], "custom threshold includes the exact boundary");
        blocked = 4;
        Check(Select(50) == players[3], "blocked lowest target yields to reachable member");
        dead = 3;
        Check(Select(50) == players[5], "skip dead member, continue across empty slots into the other party");
        hostile = 5;
        Check(Select(100) == null, "never heal a hostile or full target even at 100%");
        hostile = dead = blocked = -1;
        hp[0] = 900;
        Check(Select(100) == null && scanned == 0, "self at 90% vetoes the whole alliance scan");
        hp[0] = 1000;
        hp[2] = 940;
        Check(Select(100, 95) == null && Select(100) != null, "respect stricter Wrath threshold");
        hp[1] = 950;
        Check(Select(100) == null && scanned == 0, "own-party AoE healing takes precedence");
        hp[1] = hp[2] = 1000;
        dead = 1;
        Check(Select(100) == null && scanned == 0, "own party death reserves raise");
        dead = -1; missing = 2;
        Check(Select(100) == null && scanned == 0, "unknown own party state fails closed");
        rosterHp = rosterMax = 1000;
        Check(Select(50) == players[4], "healthy party panel entry can stand in for a missing local object");
        rosterHp = 900;
        Check(Select(100) == null && scanned == 0, "own party panel at 90% still takes precedence");
        rosterHp = 0;
        Check(Select(100) == null && scanned == 0, "dead party panel entry reserves raise");
        rosterMax = 0;
        missing = 4;
        Check(Select(50) == players[3], "ignore unresolved external slot and try another valid member");
        mapped = 4;
        Check(Select(50) == players[4], "resolve external slot without GameObject using its live entity ID");
        mapped = -1;
        missing = -1;
        hp[0] = 960; hp[3] = 0; hp[4] = hp[5] = 1000; max[4] = 1000;
        Check(Select(100) == null, "zero HP and duplicated party members excluded");
        hp[0] = 1000; hp[4] = 930;
        var receipt = Read(support, "AllianceReceipts")!;
        var at = Environment.TickCount64;
        receipt.GetType().GetMethod("Submit", B)!.Invoke(receipt, [at, 1u, 135u, 5u, 42u]);
        Check(Select(90) == null, "do not top off above the configured threshold after a request alone");
        receipt.GetType().GetMethod("Receive", B)!.Invoke(receipt, [at, 1u, 135u, 5u, 42u]);
        Check(Select(90) == players[4], "continue from 93 percent after a confirmed heal at a 90 percent trigger");
        Write(config, "AllianceHealToFull", false);
        Check(Select(90) == null, "strict threshold restored immediately on disabling follow-up");
        Write(config, "AllianceHealToFull", true);
        hp[5] = 600;
        Check(Select(90) == players[5], "critical ally before topping off");
        hp[2] = 900;
        Check(Select(90) == null, "own party before all follow-ups");
        hp[2] = hp[4] = hp[5] = 1000;
        Check(Select(90) == null, "full ally ends follow-up");
        hp[4] = 930;
        Check(Select(90) == null, "next injury must cross the threshold again");
        var delay = type.GetMethod("DelayElapsed", B)!.CreateDelegate<Func<ulong, long, int, bool>>(support);
        Check(!delay(1, 1000, 1) && !delay(2, 1800, 1) && delay(2, 2800, 1) && !delay(2, 4100, 1) &&
            !delay(0, 4200, 0) && delay(3, 4300, 0), "Wrath delay follows one continuous candidate");
        var shouldScan = type.GetMethod("ShouldScan", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<long, long, bool, int, bool>>();
        Check(shouldScan(1000, 1080, true, 0) && shouldScan(1000, 1080, true, 1),
            "enter the queue window immediately even during the pre-scan throttle");
        Check(!shouldScan(1100, 1080, false, 0), "zero delay waits for the queue window");
        Check(!shouldScan(1079, 1080, false, 1) && shouldScan(1080, 1080, false, 1),
            "delayed heals can pre-scan only when their throttle expires");
    }
}
