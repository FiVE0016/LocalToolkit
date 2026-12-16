using System.Reflection;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    static void TestPartySupportLock(Assembly dal)
    {
        var type = kit.GetType("LocalToolkit.PartySupport", true)!;
        var cfg = Activator.CreateInstance(kit.GetType("LocalToolkit.Configuration", true)!)!;
        Write(cfg, "PartySupportPriority", true);
        Write(cfg, "ManualTargetPriority", true);
        var prefs = kit.GetType("LocalToolkit.ToolboxPreferences", true)!.GetConstructors(B).Single()
            .Invoke([cfg, (Action<object>)(_ => { })]);
        const uint self = 10, friend = 20;
        uint selected = friend, member = friend;
        ulong locked = friend;
        bool dead = false, pvp = false;
        var playerType = dal.GetType("Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter", true)!;
        object Player(uint id) => RestoreProxy.CreateService(playerType, (name, _) => name switch
        {
            "get_GameObjectId" => (ulong)id, "get_EntityId" => id, "get_Address" => (nint)1,
            "get_CurrentHp" => (uint)500, "get_MaxHp" => (uint)1000, "get_IsTargetable" => true,
            "get_IsDead" => id == friend && dead, _ => null
        });
        Type Service(string name) => dal.GetType("Dalamud.Plugin.Services." + name, true)!;
        object Proxy(string service, Func<string, object?[], object?> handle) =>
            RestoreProxy.CreateService(Service(service), handle);
        var partyMember = Service("IPartyList").GetProperty("Item")!.PropertyType;
        var local = Player(self);
        var ally = Player(friend);
        var entry = RestoreProxy.CreateService(partyMember, (name, _) => name == "get_EntityId" ? member : null);
        var roster = Proxy("IPartyList", (name, _) => name switch
        {
            "get_Length" => 1, "get_Item" => entry, _ => null
        });
        var framework = Proxy("IFramework", (name, _) => name == "get_IsInFrameworkUpdateThread");
        var client = Proxy("IClientState", (name, _) => name == "get_IsLoggedIn" || name == "get_IsPvP" && pvp);
        var table = Proxy("IObjectTable", (name, _) => name == "get_LocalPlayer" ? local : null);
        var targets = Proxy("ITargetManager", (name, _) => name == "get_Target" ? (selected == self ? local : ally) : null);
        var support = type.GetConstructors(B).Single().Invoke([prefs, framework, client, null, table, targets,
            roster, null, null, (Func<ulong>)(() => locked), (Func<bool>)(() => false)]);
        var active = type.GetMethod("Active", B)!.CreateDelegate<Func<ulong, bool>>(support);
        Check(active(friend), "living selected party member enables split targeting");
        selected = self;
        Check(!active(friend), "a stale ally selection no longer routes support");
        member = self; locked = self;
        Check(!active(self), "self target is not party support");
        selected = friend; locked = friend;
        Check(!active(friend), "a friendly non-party player does not activate support");
        member = friend; dead = true;
        Check(!active(friend), "dead party member cannot receive active support");
        dead = false; pvp = true;
        Check(!active(friend), "PvP never uses PvE party support");
        pvp = false; locked = 0;
        Check(!active(friend) && !active(0), "released or borrowed target cannot receive support");
        locked = friend;
        Check(active(friend), "restored party lock re-enables support");
        Write(cfg, "PartySupportPriority", false);
        Check(!active(friend), "turning off support restores old targeting");
    }

    static void TestPartySupport()
    {
        var mode = kit.GetType("LocalToolkit.TargetPriorityAdapters", true)!
            .GetMethod("SelectionMode", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<ulong, bool, (bool ManualDps, bool ManualHealer)>>();
        Check(mode(0, false) == (false, false), "no target keeps both Wrath selectors automatic");
        Check(mode(42, false) == (true, true), "ordinary manual lock keeps both Wrath selectors manual");
        Check(mode(42, true) == (false, true), "party support lets Wrath select an enemy while healing the locked ally");
        Check(mode(0, true) == (false, false), "missing or unreachable ally restores automatic healing and attacks");

        const string key = "PartySupportPriority";
        var type = kit.GetType("LocalToolkit.Configuration", true)!;
        var legacy = JsonConvert.DeserializeObject("""{"Version":17,"ManualTargetPriority":true}""", type)!;
        var previous = JsonConvert.DeserializeObject(
            """{"Version":18,"ManualTargetPriority":true,"ManualTargetSingleTargetOnly":true,"UnlockOnTargetDeath":true,"PvpTargeting":true}""",
            type)!;
        Check(new[] { Activator.CreateInstance(type)!, legacy, previous }.All(c => Read(c, key) is false),
            "party support defaults off for fresh and existing v17/v18 settings");
        Check(Read(legacy, "ManualTargetPriority") is true && Read(previous, "ManualTargetSingleTargetOnly") is true,
            "loading old settings preserves manual target priority and single-target preferences");

        var copy = type.GetMethod("Copy", B)!;
        object RoundTrip(object settings) => JsonConvert.DeserializeObject(JsonConvert.SerializeObject(settings), type)!;
        var enabled = copy.Invoke(previous, null)!;
        Write(enabled, key, true);
        var saved = RoundTrip(enabled);
        Check(Read(previous, key) is false && Read(saved, key) is true &&
            Read(saved, "ManualTargetPriority") is true && Read(saved, "ManualTargetSingleTargetOnly") is true &&
            Read(saved, "UnlockOnTargetDeath") is true && Read(saved, "PvpTargeting") is true,
            "party support saves on a copy without altering manual targeting, death release or PvP options");
        var disabled = copy.Invoke(saved, null)!;
        Write(disabled, key, false);
        var restored = RoundTrip(disabled);
        Check(Read(saved, key) is true && Read(restored, key) is false && Read(restored, "ManualTargetPriority") is true,
            "disabling party support preserves the original copy and leaves manual targeting active");
    }
}
