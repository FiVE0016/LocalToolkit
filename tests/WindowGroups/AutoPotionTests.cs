using System.Reflection;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    static void TestAutoPotion(Assembly dal)
    {
        const string combatKey = "AutoUseHealingPotionsInCombatOnly";
        const string dutyKey = "AutoUseHealingPotionsInDutyOnly";
        var type = kit.GetType("LocalToolkit.Configuration", true)!;
        var settings = JsonConvert.DeserializeObject(
            """{"Version":18,"AutoUseHealingPotions":true,"AutoUseHealingPotionsInDutyOnly":true}""", type)!;
        var flags = new HashSet<string>();
        var condition = RestoreProxy.CreateService(dal.GetType("Dalamud.Plugin.Services.ICondition", true)!,
            (name, args) => name == "get_Item" && flags.Contains(args[0]!.ToString()!));
        var allows = kit.GetType("LocalToolkit.AutoPotionModule", true)!
            .GetMethod("AllowsUse", BindingFlags.Static | BindingFlags.NonPublic)!;
        bool Allowed(params string[] active)
        {
            flags.Clear();
            flags.UnionWith(active);
            return (bool)allows.Invoke(null, [settings, condition])!;
        }

        Check(Read(settings, combatKey) is false && Allowed("BoundByDuty") && !Allowed("InCombat"),
            "old duty-only settings keep their behavior until combat filtering is enabled");
        var old = settings;
        settings = type.GetMethod("Copy", B)!.Invoke(old, null)!;
        Write(settings, combatKey, true);
        settings = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(settings), type)!;
        Check(Read(old, combatKey) is false && Read(settings, combatKey) is true && Read(settings, dutyKey) is true,
            "duty and combat filters persist independently without mutating prior settings");
        foreach (var duty in new[] { "BoundByDuty", "BoundByDuty56", "BoundByDuty95" })
        {
            Check(!Allowed(duty), $"{duty}: entering a duty with missing HP cannot trigger a potion");
            Check(Allowed(duty, "InCombat"), $"{duty}: combat allows normal potion selection");
            Check(!Allowed(duty), $"{duty}: combat ending blocks potion use again");
            Check(Allowed(duty, "InCombat"), $"{duty}: the next pull re-enables potion selection");
        }
        Check(!Allowed() && !Allowed("InCombat"), "both filters block use outside a duty");
        Write(settings, dutyKey, false);
        Check(!Allowed() && Allowed("InCombat"), "combat filter works independently in the open world");
        Write(settings, combatKey, false);
        Check(Allowed(), "disabling both restrictions restores unrestricted PvE potion selection");
        Write(settings, "AutoUseHealingPotions", false);
        Check(!Allowed("BoundByDuty", "InCombat"), "the main potion switch always takes precedence");
    }
}
