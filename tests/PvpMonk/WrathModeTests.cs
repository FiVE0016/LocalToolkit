using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using BF = System.Reflection.BindingFlags;

internal static class WrathModeTests
{
    internal static void Run(Assembly wrath, Assembly kit, Func<MethodBase, Instruction[]> read,
        Action<bool, string> check)
    {
        // Inspect the exact assembly loaded for this round. Do not invoke either Wrath code path.
        var replacer = wrath.GetType("WrathCombo.Core.ActionReplacer", true)!;
        var cache = replacer.GetField("LastActionInvokeFor", BF.Instance | BF.Public)!;
        var helper = wrath.GetType("WrathCombo.AutoRotation.AutoRotationController+AutoRotationHelper", true)!;
        var hotbar = read(replacer.GetMethod("GetAdjustedActionDetour", BF.Instance | BF.NonPublic)!);
        var auto = read(helper.GetMethod("InvokeCombo", BF.Static | BF.Public)!);
        bool LoadsCache(Instruction i) => i.Op == OpCodes.Ldfld && cache.Equals(i.Operand);
        bool UsesCache(Instruction i, string accessor) => i.Op == OpCodes.Callvirt &&
            i.Operand is MethodInfo m && m.DeclaringType == cache.FieldType && m.Name == accessor;

        check(cache.FieldType == typeof(Dictionary<uint, uint>), "Wrath action cache uses unsigned button and action IDs");
        check(Enumerable.Range(0, hotbar.Length - 2).Any(i => LoadsCache(hotbar[i]) &&
            hotbar[i + 1].Op == OpCodes.Ldarg_2 && UsesCache(hotbar[i + 2], "get_Item")),
            "hotbar reads LastActionInvokeFor by input button");
        check(Enumerable.Range(0, hotbar.Length - 5).Any(i => LoadsCache(hotbar[i]) &&
            hotbar[i + 1].Op == OpCodes.Ldarg_2 && hotbar[i + 4].Operand is MethodInfo { Name: "GetAdjustedAction" } &&
            UsesCache(hotbar[i + 5], "set_Item")), "hotbar caches the adjusted action for that button");
        var button = Array.FindIndex(auto, i => i.Operand is MethodInfo { Name: "GetActionId" } m &&
            m.DeclaringType?.FullName == "WrathCombo.Native.CustomActionHelper");
        var invoke = Array.FindIndex(auto, i => i.Operand is MethodInfo { Name: "TryInvoke" });
        var write = Array.FindIndex(auto, LoadsCache);
        check(button >= 0 && button < invoke && invoke < write && write + 3 < auto.Length &&
            auto[write - 1].Operand is MethodInfo { Name: "get_ActionReplacer" } &&
            UsesCache(auto[write + 3], "set_Item"), "autorotation also writes the virtual button to LastActionInvokeFor");

        var preset = wrath.GetType("WrathCombo.Combos.Preset", true)!;
        var pvpMarker = wrath.GetType("WrathCombo.Attributes.PvPCustomComboAttribute", true)!;
        object Preset(string name, int id, bool pvp)
        {
            var field = preset.GetField(name, BF.Static | BF.Public)!;
            check(Convert.ToInt32(field.GetRawConstantValue()) == id &&
                field.IsDefined(pvpMarker, false) == pvp, $"Wrath {name} ID and PvP marker");
            return Enum.ToObject(preset, id);
        }
        var splitShot = Preset("MCH_ST_SimpleMode", 8001, false);
        var blastCharge = Preset("MCHPvP_BurstMode", 118000, true);
        var active = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(preset, typeof(bool)))!;
        var count = kit.GetType("LocalToolkit.PvpWrathMode", true)!
            .GetMethod("CountForeign", BF.Static | BF.NonPublic, [typeof(IDictionary), typeof(bool)])!
            .CreateDelegate<Func<IDictionary, bool, int>>();
        check(count(active, true) == 0 && count(active, false) == 0, "no active Wrath presets");
        active[splitShot] = true;
        active[blastCharge] = false;
        check(count(active, false) == 0 && count(active, true) == 1, "entering PvP with the PvE preset still cached");
        active[blastCharge] = true;
        check(count(active, false) == 1 && count(active, true) == 1, "mixed cache counts only the opposite mode");
        active[splitShot] = false;
        check(count(active, true) == 0 && count(active, false) == 1, "leaving PvP with the PvP preset still cached");
        active[blastCharge] = false;
        check(count(active, true) == 0 && count(active, false) == 0 && active.Count == 2, "disabled entries stay untouched");
    }
}
