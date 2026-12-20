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

        CheckAllianceHealing(wrath, kit, preset, read, check);
        AllianceRaiseTests.Run(wrath, kit, read, check);
    }

    private static void CheckAllianceHealing(Assembly wrath, Assembly kit, Type preset,
        Func<MethodBase, Instruction[]> read, Action<bool, string> check)
    {
        const BF statics = BF.Static | BF.Public | BF.NonPublic;
        const BF instance = BF.Instance | BF.Public | BF.NonPublic;
        var controller = wrath.GetType("WrathCombo.AutoRotation.AutoRotationController", true)!;
        var config = controller.GetField("cfg", statics)!.FieldType;
        var mode = config.GetProperty("HealerRotationMode", instance)!.PropertyType;
        check(config == wrath.GetType("WrathCombo.AutoRotation.AutoRotationConfigIPCWrapper") &&
            config.GetProperty("QueueWindow", instance)?.PropertyType == typeof(float) &&
            mode.FullName == "WrathCombo.API.Enum.HealerRotationMode" && mode.Assembly.GetName().Name == "WrathCombo.API" &&
            mode.IsEnumDefined("Manual") && mode.IsEnumDefined("Lowest_Current") && mode.IsEnumDefined("Highest_Current"),
            "effective Wrath healer mode and queue window");
        var settings = config.GetProperty("HealerSettings", instance)!.PropertyType;
        check(settings.GetProperty("SingleTargetHPP")?.PropertyType == typeof(int) &&
            settings.GetProperty("AoETargetHPP")?.PropertyType == typeof(int) &&
            settings.GetProperty("AoEHealTargetCount")?.PropertyType == typeof(int?) &&
            settings.GetProperty("HealDelay")?.PropertyType == typeof(int), "Wrath effective party safety thresholds");
        foreach (var (name, expected) in new[] { ("TimeToHeal", typeof(DateTime?)), ("HealThrottle", typeof(long)),
                     ("AutorotRaidwiding", typeof(bool)), ("TankbusterHandled", typeof(bool)) })
            check(controller.GetField(name, statics)?.FieldType == expected, $"Wrath party priority field {name}");
        var functions = wrath.GetType("WrathCombo.CustomComboNS.Functions.CustomComboFunctions", true)!;
        check(functions.GetProperty("RemainingGCD", statics)?.GetMethod?.ReturnType == typeof(float),
            "Wrath GCD timing in seconds");

        // Bind metadata only. Reading static Wrath values would initialize its game services.
        var healing = kit.GetType("LocalToolkit.WrathAllianceHealing", true)!;
        var constructor = healing.GetConstructor(instance, [typeof(Assembly)])!;
        check(healing.IsInstanceOfType(constructor.Invoke([wrath])), "alliance healing binds to this Wrath load");
        var hasSingle = healing.GetMethod("HasSingleHeal", statics, [typeof(IDictionary), typeof(uint)])!
            .CreateDelegate<Func<IDictionary, uint, bool>>();
        var actionsType = controller.GetProperty("_autoActions", statics)!.GetMethod!.ReturnType;
        check(actionsType == typeof(Dictionary<,>).MakeGenericType(preset, typeof(bool)), "Wrath active preset dictionary");
        var actions = (IDictionary)Activator.CreateInstance(actionsType)!;
        var jobs = new[] {
            (Job: 24u, Simple: "WHM_SimpleSTHeals", Advanced: "WHM_STHeals", Area: "WHM_AoEHeals"),
            (Job: 28u, Simple: "SCH_Simple_ST_Heal", Advanced: "SCH_ST_Heal", Area: "SCH_AoE_Heal"),
            (Job: 33u, Simple: "AST_Simple_ST_Heals", Advanced: "AST_ST_Heals", Area: "AST_AoE_Heals"),
            (Job: 40u, Simple: "SGE_ST_Simple_Heal", Advanced: "SGE_ST_Advanced_Heal", Area: "SGE_AoE_Advanced_Heal"),
        };
        foreach (var job in jobs)
        {
            actions.Clear();
            actions[Enum.Parse(preset, job.Area)] = true;
            check(!hasSingle(actions, job.Job), $"{job.Area} alone cannot authorize single-target healing");
            foreach (var name in new[] { job.Simple, job.Advanced })
            {
                var key = Enum.Parse(preset, name);
                actions[key] = false;
                check(!hasSingle(actions, job.Job), $"disabled {name} cannot authorize healing");
                actions[key] = true;
                check(jobs.All(other => hasSingle(actions, other.Job) == (other.Job == job.Job)) &&
                    !hasSingle(actions, 19u), $"{name} authorizes only its own healing job");
                actions.Remove(key);
            }
        }

        var adapter = kit.GetType("LocalToolkit.WrathTankTargetAdapter", true)!;
        var callback = adapter.GetMethod("TryAllianceHeal", statics, [typeof(bool), typeof(bool)])!;
        var tryHeal = callback.CreateDelegate<Func<bool, bool, bool>>();
        check(!tryHeal(false, false) && !tryHeal(true, false) && !tryHeal(false, true) && !tryHeal(true, true),
            "inactive alliance healing always yields to Wrath");

        // Exercise the production rewrite on the real body without patching or calling the controller.
        var process = controller.GetMethod("ProcessAutoActions", statics,
            [typeof(uint).MakeByRefType(), typeof(bool), typeof(bool)])!;
        var before = read(process);
        var generator = new DynamicMethod("ReadAllianceEntry", typeof(void), Type.EmptyTypes).GetILGenerator();
        var harmony = (Assembly)kit.GetType("LocalToolkit.TargetHarmonyPatch", true)!
            .GetMethod("GetAssembly", statics)!.Invoke(null, null)!;
        var current = harmony.GetType("HarmonyLib.PatchProcessor", true)!.GetMethod("GetCurrentInstructions",
            [typeof(MethodBase), typeof(int), typeof(ILGenerator)])!;
        var source = (IList)current.Invoke(null, [process, int.MaxValue, generator])!;
        var rewritten = (IList)adapter.GetMethod("RewriteTankTarget", statics)!
            .Invoke(null, [source, generator, process])!;
        var instruction = harmony.GetType("HarmonyLib.CodeInstruction", true)!;
        var opcode = instruction.GetField("opcode")!;
        var operand = instruction.GetField("operand")!;
        var labels = instruction.GetField("labels")!;
        OpCode Op(int index) => (OpCode)opcode.GetValue(rewritten[index])!;
        check(process.ReturnType == typeof(bool) && source.Count == before.Length && rewritten.Count >= before.Length + 6 &&
            Op(0) == OpCodes.Ldarg_1 && Op(1) == OpCodes.Ldarg_2 && Op(2) == OpCodes.Call &&
            callback.Equals(operand.GetValue(rewritten[2])) && Op(3) == OpCodes.Brfalse &&
            operand.GetValue(rewritten[3]) is Label resume && ((IEnumerable<Label>)labels.GetValue(rewritten[6])!).Contains(resume) &&
            Op(4) == OpCodes.Ldc_I4_0 && Op(5) == OpCodes.Ret && ReferenceEquals(source[0], rewritten[6]),
            "only an accepted alliance heal ends ProcessAutoActions, otherwise resume at the original first instruction");

        CheckRetargetRewrite(wrath, kit, adapter, current, opcode, operand, check);
        var query = controller.GetNestedType("DPSTargeting", BF.Public)!.GetMethod("Query", statics)!;
        var il = new DynamicMethod("ReadHpFloor", typeof(void), Type.EmptyTypes).GetILGenerator();
        var initial = (IList)current.Invoke(null, [query, int.MaxValue, il])!;
        var filtered = (IList)adapter.GetMethod("RewriteTankTarget", statics)!.Invoke(null, [initial, il, query])!;
        var filter = adapter.GetMethod("FilterInvulnerability", statics)!;
        var spot = Enumerable.Range(0, filtered.Count).Single(i => filter.Equals(operand.GetValue(filtered[i])));
        check(operand.GetValue(filtered[spot - 2]) is MethodInfo { Name: "get_IsInvincible" } &&
            (OpCode)opcode.GetValue(filtered[spot - 1])! == OpCodes.Ldarg_0 &&
            (OpCode)opcode.GetValue(filtered[spot + 1])! == OpCodes.Brtrue_S &&
            filter.GetParameters()[1].ParameterType == query.GetParameters()[0].ParameterType &&
            filter.Invoke(null, [false, null]) is false && filter.Invoke(null, [true, null]) is true,
            "HP floor checks receive the current enemy, original invulnerability preserved when inactive");
        var selection = adapter.GetNestedType("WrathSelection", BF.NonPublic)!;
        var selectionAdapter = Activator.CreateInstance(selection, BF.Instance | BF.NonPublic, null, [wrath], null);
        check(selection.GetProperty("AreaTargets", BF.Instance | BF.NonPublic)!.GetValue(selectionAdapter) is Delegate,
            "Wrath provides per-skill area targets for the locked-HP filter");
    }

    private delegate bool RetargetReplay(uint spell, ref ulong requested, ulong substitute);

    private static void CheckRetargetRewrite(Assembly wrath, Assembly kit, Type adapter, MethodInfo current,
        FieldInfo opcode, FieldInfo operand, Action<bool, string> check)
    {
        const BF statics = BF.Static | BF.Public | BF.NonPublic;
        var target = wrath.GetType("WrathCombo.Data.ActionWatching", true)!.GetMethod("CheckForChangedTarget", statics,
            [typeof(uint), typeof(ulong).MakeByRefType(), typeof(uint).MakeByRefType()])!;
        var callback = adapter.GetMethod("KeepWrathTwoEnemyAttack", statics)!;
        var replay = new DynamicMethod("ReplayAllianceRedirect", typeof(bool),
            [typeof(uint), typeof(ulong).MakeByRefType(), typeof(ulong)], adapter.Module, skipVisibility: true);
        var il = replay.GetILGenerator();
        var original = (IList)current.Invoke(null, [target, int.MaxValue, il])!;
        var code = (IList)adapter.GetMethod("RewriteTankTarget", statics)!.Invoke(null, [original, il, target])!;
        OpCode Op(int i) => (OpCode)opcode.GetValue(code[i])!;
        object? Arg(int i) => operand.GetValue(code[i]);
        var store = code.Count - 8;
        check(target.ReturnType == typeof(bool) && code.Count == original.Count + 8 &&
            Op(0) == OpCodes.Ldarg_1 && Op(1) == OpCodes.Ldind_I8 && Op(2) == OpCodes.Stloc &&
            Arg(2) is LocalBuilder saved && saved.LocalType == typeof(ulong) && ReferenceEquals(code[3], original[0]),
            "Wrath retarget entry saves the explicit 64-bit recipient before resolving a replacement");
        check(ReferenceEquals(code[store], original[original.Count - 3]) && Op(store) == OpCodes.Stind_I8 &&
            Op(store + 1) == OpCodes.Ldarg_0 && Op(store + 2) == OpCodes.Ldloc && ReferenceEquals(Arg(2), Arg(store + 2)) &&
            Op(store + 3) == OpCodes.Ldarg_1 && Op(store + 4) == OpCodes.Call && callback.Equals(Arg(store + 4)) &&
            Op(store + 5) == OpCodes.Ret && Op(store + 6) == OpCodes.Ldc_I4_1 && Op(store + 7) == OpCodes.Ret,
            "Wrath retarget success returns the recipient guard result immediately after the original write");

        // Emit only the actual injected entry and exit. A supplied ID stands in for Wrath's live target lookup.
        il.Emit(Op(0));
        il.Emit(Op(1));
        il.Emit(Op(2), (LocalBuilder)Arg(2)!);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(Op(store));
        il.Emit(Op(store + 1));
        il.Emit(Op(store + 2), (LocalBuilder)Arg(store + 2)!);
        il.Emit(Op(store + 3));
        il.Emit(Op(store + 4), (MethodInfo)Arg(store + 4)!);
        il.Emit(Op(store + 5));
        var route = replay.CreateDelegate<RetargetReplay>();
        var scope = kit.GetType("LocalToolkit.PartySupport", true)!.GetField("allianceRequest", statics)!;
        var previous = scope.GetValue(null);
        const ulong external = 0x100000014UL, self = 1;
        try
        {
            scope.SetValue(null, (135u, external, long.MaxValue));
            var recipient = external;
            check(!route(135, ref recipient, self) && recipient == external,
                "rewritten Cure II keeps its original alliance recipient instead of the substitute self");
            recipient = external + 1;
            check(route(135, ref recipient, self) && recipient == self,
                "rewritten Cure II keeps Wrath routing for a different recipient");
            scope.SetValue(null, null);
            recipient = external;
            check(route(135, ref recipient, self) && recipient == self,
                "rewritten Cure II resumes normal Wrath routing outside the request scope");
        }
        finally { scope.SetValue(null, previous); }
    }
}
