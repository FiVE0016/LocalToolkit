using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Dalamud.Game.ClientState.Objects.Types;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private static readonly Guid SupportedTankTargetModule = new("484f5386-49db-45ed-99d9-5f49b28999f9");
    private const string TankTargetHarmonyOwner = "local.localtoolkit.wrath-tank-target";
    private const string AutoRotationControllerName = "WrathCombo.AutoRotation.AutoRotationController";
    private const string AutoRotationHelperName = AutoRotationControllerName + "+AutoRotationHelper";
    private const string ComboFunctionsName = "WrathCombo.CustomComboNS.Functions.CustomComboFunctions";

    [Flags]
    private enum CandidateFilters { None = 0, Invulnerability = 1, LineOfSight = 2 }

    [ThreadStatic]
    private static CandidateFilters ignoredCandidateFilters;

    private static IReadOnlyList<TargetHarmonyPatch> CreateTankTargetPatches(Assembly wrath)
    {
        var helper = wrath.GetType(AutoRotationHelperName, throwOnError: true)!;
        var factory = typeof(WrathTankTargetAdapter).GetMethod(nameof(CreateTankTargetTranspiler),
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var single = helper.GetMethod("ExecuteST", BindingFlags.Static | BindingFlags.Public)!;
        var area = helper.GetMethod("ExecuteAoE", BindingFlags.Static | BindingFlags.Public)!;
        var controller = wrath.GetType(AutoRotationControllerName, throwOnError: true)!;
        var run = controller.GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic, Type.EmptyTypes)!;
        var process = controller.GetMethod("ProcessAutoActions", BindingFlags.Static | BindingFlags.NonPublic,
            [typeof(uint).MakeByRefType(), typeof(bool), typeof(bool)])!;
        var query = controller.GetNestedType("DPSTargeting", BindingFlags.Public)!
            .GetMethod("Query", BindingFlags.Static | BindingFlags.NonPublic, [typeof(IBattleChara)])!;
        var retarget = wrath.GetType("WrathCombo.Data.ActionWatching", throwOnError: true)!.GetMethod(
            "CheckForChangedTarget", BindingFlags.Static | BindingFlags.Public,
            [typeof(uint), typeof(ulong).MakeByRefType(), typeof(uint).MakeByRefType()])!;
        if (wrath.GetName().Name != "WrathCombo" || (wrath.ManifestModule.ModuleVersionId != SupportedTankTargetModule &&
            !PluginCompatibility.MatchesMethods(wrath, single, area, query, run, process, retarget)))
            throw new InvalidOperationException("WrathCombo 的自动选敌方法已变化，保留原选敌。");
        ValidateMethod(single, 965, 1, 3, 6, 4, typeof(bool));
        ValidateMethod(area, 1331, 4, 14, 16, 28, typeof(int?));
        if (run.ReturnType != typeof(void) || run.GetMethodBody()?.GetILAsByteArray()?.Length != 1193)
            throw UnexpectedTankTargetInstructions(run);
        if (query.ReturnType != typeof(bool) || query.GetMethodBody()?.GetILAsByteArray()?.Length != 245)
            throw UnexpectedTankTargetInstructions(query);
        if (process.ReturnType != typeof(bool) || process.GetMethodBody()?.GetILAsByteArray()?.Length != 510)
            throw UnexpectedTankTargetInstructions(process);
        if (retarget.ReturnType != typeof(bool) || retarget.GetMethodBody()?.GetILAsByteArray()?.Length != 66)
            throw UnexpectedTankTargetInstructions(retarget);
        return [new(single, factory, TankTargetHarmonyOwner), new(area, factory, TankTargetHarmonyOwner),
            new(query, factory, TankTargetHarmonyOwner), new(run, factory, TankTargetHarmonyOwner),
            new(process, factory, TankTargetHarmonyOwner), new(retarget, factory, TankTargetHarmonyOwner)];
    }

    private static void ValidateMethod(MethodInfo method, int expectedLength, int target, int targetId, int action,
        int extra, Type extraType)
    {
        var body = method.GetMethodBody()!;
        var parameters = method.GetParameters();
        if (body.GetILAsByteArray()?.Length != expectedLength || method.ReturnType != typeof(bool) ||
            parameters.Length != 4 || parameters[0].ParameterType != typeof(Enum) ||
            parameters[1].ParameterType.FullName != "WrathCombo.Combos.Preset" ||
            parameters[2].ParameterType.FullName != "WrathCombo.Core.PresetStorage+PresetData" ||
            parameters[3].ParameterType != typeof(uint) || body.LocalVariables.Count <= Math.Max(action, extra) ||
            body.LocalVariables[target].LocalType != typeof(IBattleChara) ||
            body.LocalVariables[targetId].LocalType != typeof(ulong) ||
            body.LocalVariables[action].LocalType != typeof(uint) ||
            body.LocalVariables[extra].LocalType != extraType)
            throw new InvalidOperationException($"WrathCombo {method.Name} 的方法结构与已验证版本不一致。");
    }

    private static DynamicMethod CreateTankTargetTranspiler(MethodBase original)
    {
        var instructionType = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", throwOnError: true)!;
        var instructions = typeof(IEnumerable<>).MakeGenericType(instructionType);
        var method = new DynamicMethod("RewriteWrathTankTarget", instructions, [instructions, typeof(ILGenerator), typeof(MethodBase)],
            typeof(WrathTankTargetAdapter).Module, skipVisibility: true);
        method.DefineParameter(1, ParameterAttributes.None, "instructions");
        method.DefineParameter(2, ParameterAttributes.None, "generator");
        method.DefineParameter(3, ParameterAttributes.None, "original");
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, typeof(WrathTankTargetAdapter).GetMethod(nameof(RewriteTankTarget),
            BindingFlags.Static | BindingFlags.NonPublic)!);
        il.Emit(OpCodes.Castclass, instructions);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable RewriteTankTarget(IEnumerable source, ILGenerator generator, MethodBase original)
    {
        var isArea = original.Name == "ExecuteAoE";
        var target = isArea ? 4 : 1;
        var targetId = isArea ? 14 : 3;
        var action = isArea ? 16 : 6;
        var code = new TankTargetInstructions(source);
        var instructions = code.List;
        var originalInstructions = instructions.Cast<object>().ToArray();
        if (original.Name == "RezParty")
        {
            RewriteRaiseSwiftcast(code, originalInstructions, original);
            return instructions;
        }
        if (original.Name == "CheckRezTarget")
        {
            RewriteAllianceRaise(code, originalInstructions, original);
            return instructions;
        }
        if (original.Name == "Query")
        {
            RewriteCandidateFilters(code, originalInstructions, original);
            return instructions;
        }
        if (original.Name == "Run")
        {
            RewriteCombatPreflight(code, originalInstructions, original, generator);
            return instructions;
        }
        if (original.Name == "ProcessAutoActions")
        {
            RewriteWrathAreaLock(code, originalInstructions, original);
            // The normal call comes after Wrath's own heals, cleanse, raise and mitigation checks.
            var resumeRotation = generator.DefineLabel();
            code.InsertBefore(originalInstructions[0],
            [
                code.New(OpCodes.Ldarg_1),
                code.New(OpCodes.Ldarg_2),
                code.New(OpCodes.Call, TankCallback(nameof(TryAllianceHeal))),
                code.New(OpCodes.Brfalse, resumeRotation),
                code.New(OpCodes.Ldc_I4_0),
                code.New(OpCodes.Ret),
            ]);
            code.GetLabels(originalInstructions[0]).Add(resumeRotation);
            return instructions;
        }
        if (original.Name == "CheckForChangedTarget")
        {
            RewriteWrathTwoEnemyRetarget(code, originalInstructions, original, generator);
            return instructions;
        }

        if (isArea)
            RewriteWrathAreaEntry(code, originalInstructions, original, generator);
        else
        {
            RewriteWrathSingleTargetAfterResolution(code, originalInstructions, original, generator);
            RewriteWrathTwoEnemyUseAction(code, originalInstructions, original);
        }
        RewriteInitialSelection(code, originalInstructions, original, generator, isArea);
        var comboCalls = Enumerable.Range(0, originalInstructions.Length).Where(index =>
            code.Calls(originalInstructions[index], AutoRotationHelperName, "InvokeCombo")).ToArray();
        if (comboCalls.Length != (isArea ? 2 : 1))
            throw UnexpectedTankTargetInstructions(original);

        var combo = comboCalls[^1];
        if (!code.Calls(originalInstructions[combo + 1], ComboFunctionsName, "OriginalHook") ||
            !code.UsesLocal(originalInstructions[combo + 2], OpCodes.Stloc_S, action))
            throw UnexpectedTankTargetInstructions(original);

        if (isArea)
            AddAreaObservers(code, originalInstructions, generator, combo);
        else
        {
            // ActionReady itself can return early when a manual hard target is occluded.
            var beforeReady = originalInstructions[combo + 3];
            var afterObservation = generator.DefineLabel();
            var observation = new List<object>
            {
                code.New(OpCodes.Ldloc_S, (byte)4),
                code.New(OpCodes.Brtrue, afterObservation),
            };
            observation.AddRange(LoadHealFlag(code, original));
            observation.AddRange([
                code.New(OpCodes.Brtrue, afterObservation),
                code.New(OpCodes.Ldarg_0),
                code.New(OpCodes.Ldloc_S, (byte)action),
                code.New(OpCodes.Ldloc_1),
                code.New(OpCodes.Call, TankCallback(nameof(ObserveWrathSight))),
            ]);
            code.InsertBefore(beforeReady, observation);
            code.GetLabels(beforeReady).Add(afterObservation);
        }

        // These checks come after ActionReady. AoE has also passed Wrath's queue and initial target-count checks.
        // Rewrite before either method checks range or publishes the target to Wrath's hard-target setting.
        var anchor = originalInstructions.Skip(combo + 3).FirstOrDefault(instruction => isArea
            ? code.LoadsField(instruction, "WrathCombo.Data.ActionWatching", "ActionSheet")
            : code.LoadsField(instruction, "WrathCombo.Combos.PvE.NIN", "MudraSigns"))
            ?? throw UnexpectedTankTargetInstructions(original);
        var anchorIndex = Array.IndexOf(originalInstructions, anchor);
        if (!code.UsesLocal(originalInstructions[anchorIndex + 1], OpCodes.Ldloc_S, action))
            throw UnexpectedTankTargetInstructions(original);

        var setter = originalInstructions.Take(combo).Select(code.GetOperand).OfType<MethodInfo>().LastOrDefault(method =>
            method.Name == "set_OverrideTarget" && method.DeclaringType?.FullName == ComboFunctionsName)
            ?? throw UnexpectedTankTargetInstructions(original);
        var getTargetId = typeof(IGameObject).GetProperty(nameof(IGameObject.GameObjectId))!.GetMethod!;
        var resolve = typeof(WrathTankTargetAdapter).GetMethod(nameof(TryResolveTankTarget),
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var selected = generator.DeclareLocal(typeof(IBattleChara));
        var resume = generator.DefineLabel();
        var replace = generator.DefineLabel();
        var prefix = new List<object>();
        object loadExplicitTarget;

        if (isArea)
        {
            // Wrath branches over its new target assignment when the resolver did not retarget.
            // Keep that exact boolean so a hostile resolver's deliberate target is respected too.
            var changedBranch = Enumerable.Range(0, combo - 3).SingleOrDefault(index =>
                code.GetOpcode(originalInstructions[index]) == OpCodes.Brfalse_S &&
                code.UsesLocal(originalInstructions[index + 1], OpCodes.Ldloc_S, targetId) &&
                code.Calls(originalInstructions[index + 2], "WrathCombo.Extensions.GameObjectExtensions", "GetBattleChara") &&
                code.UsesLocal(originalInstructions[index + 3], OpCodes.Stloc_S, target));
            if (changedBranch == 0)
                throw UnexpectedTankTargetInstructions(original);
            var changed = generator.DeclareLocal(typeof(bool));
            code.InsertBefore(originalInstructions[changedBranch],
                [code.New(OpCodes.Dup), code.New(OpCodes.Stloc, changed)]);
            loadExplicitTarget = code.New(OpCodes.Ldloc, changed);
        }
        else
        {
            prefix.AddRange(LoadHealFlag(code, original));
            prefix.Add(code.New(OpCodes.Brtrue, resume));
            loadExplicitTarget = code.New(OpCodes.Ldloc_S, (byte)4);
        }

        prefix.Add(code.New(OpCodes.Ldarg_0));
        prefix.Add(code.New(OpCodes.Ldarga_S, (byte)3));
        prefix.Add(code.New(OpCodes.Ldloca_S, (byte)action));
        prefix.Add(isArea ? code.New(OpCodes.Ldloc_S, (byte)target) : code.New(OpCodes.Ldloc_1));
        prefix.Add(code.New(isArea ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
        prefix.Add(loadExplicitTarget);
        if (isArea)
        {
            prefix.Add(code.New(OpCodes.Ldloca_S, (byte)28));
            prefix.Add(code.New(OpCodes.Call, typeof(int?).GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!));
        }
        else
        {
            prefix.Add(code.New(OpCodes.Ldc_I4_0));
        }
        prefix.Add(code.New(OpCodes.Ldloca, selected));
        prefix.Add(code.New(OpCodes.Call, resolve));
        prefix.Add(code.New(OpCodes.Brfalse, resume));
        prefix.Add(code.New(OpCodes.Ldloc, selected));
        prefix.Add(code.New(OpCodes.Brtrue, replace));
        prefix.Add(code.New(OpCodes.Ldc_I4_0));
        prefix.Add(code.New(OpCodes.Ret));

        var loadSelected = code.New(OpCodes.Ldloc, selected);
        code.GetLabels(loadSelected).Add(replace);
        prefix.Add(loadSelected);
        prefix.Add(code.New(OpCodes.Dup));
        prefix.Add(isArea ? code.New(OpCodes.Stloc_S, (byte)target) : code.New(OpCodes.Stloc_1));
        prefix.Add(code.New(OpCodes.Dup));
        prefix.Add(code.New(OpCodes.Callvirt, getTargetId));
        prefix.Add(isArea ? code.New(OpCodes.Stloc_S, (byte)targetId) : code.New(OpCodes.Stloc_3));
        prefix.Add(code.New(OpCodes.Call, setter));
        code.InsertBefore(anchor, prefix);
        code.GetLabels(anchor).Add(resume);
        return instructions;
    }

    private static IReadOnlyList<IBattleChara> ReadTankCandidates(Func<IEnumerable<IBattleChara>> candidates,
        bool includeInvulnerable, bool includeBlockedSight)
    {
        var previous = ignoredCandidateFilters;
        ignoredCandidateFilters = (includeInvulnerable ? CandidateFilters.Invulnerability : CandidateFilters.None) |
                                  (includeBlockedSight ? CandidateFilters.LineOfSight : CandidateFilters.None);
        try { return candidates().ToArray(); }
        finally { ignoredCandidateFilters = previous; }
    }

    // Diagnostic reads may include invulnerable enemies, but a locked HP floor never
    // counts as an attack candidate, even during those scoped reads.
    private static bool FilterInvulnerability(bool invulnerable, IBattleChara candidate) =>
        (invulnerable && (ignoredCandidateFilters & CandidateFilters.Invulnerability) == 0) ||
        Volatile.Read(ref active)?.SkipFloor(candidate) == true;

    private static bool FilterLineOfSight(bool visible) =>
        visible || (ignoredCandidateFilters & CandidateFilters.LineOfSight) != 0;

    private static MethodInfo TankCallback(string name) => typeof(WrathTankTargetAdapter).GetMethod(name,
        BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void RewriteCandidateFilters(TankTargetInstructions code, object[] original, MethodBase method)
    {
        // Keep all Wrath candidate restrictions besides the predicate explicitly requested by our scoped read.
        var invulnerable = Array.FindIndex(original, instruction =>
            code.Calls(instruction, "WrathCombo.Extensions.StatusExtensions", "get_IsInvincible"));
        var lineOfSight = Array.FindIndex(original, instruction =>
            code.Calls(instruction, ComboFunctionsName, "IsInLineOfSight"));
        if (invulnerable < 0 || lineOfSight <= invulnerable ||
            code.GetOpcode(original[invulnerable + 1]) != OpCodes.Brtrue_S ||
            code.GetOpcode(original[lineOfSight + 1]) != OpCodes.Ret)
            throw UnexpectedTankTargetInstructions(method);

        code.InsertBefore(original[invulnerable + 1],
            [code.New(OpCodes.Ldarg_0), code.New(OpCodes.Call, TankCallback(nameof(FilterInvulnerability)))]);
        code.InsertBefore(original[lineOfSight + 1], [code.New(OpCodes.Call, TankCallback(nameof(FilterLineOfSight)))]);
    }

    private static void RewriteCombatPreflight(TankTargetInstructions code, object[] original, MethodBase method,
        ILGenerator generator)
    {
        var enabled = Array.FindIndex(original, instruction =>
            code.CallsVirtual(instruction, "WrathCombo.AutoRotation.AutoRotationConfigIPCWrapper", "get_Enabled"));
        if (enabled < 0 || code.GetOpcode(original[enabled + 1]) != OpCodes.Brtrue_S)
            throw UnexpectedTankTargetInstructions(method);
        code.InsertBefore(original[enabled + 1],
            [code.New(OpCodes.Dup), code.New(OpCodes.Call, TankCallback(nameof(ObserveWrathTwoEnemies)))]);

        var skip = Array.FindIndex(original, instruction =>
            code.Calls(instruction, AutoRotationControllerName, "ShouldSkipAutorotation"));
        if (skip < 0 || code.GetOpcode(original[skip + 1]) != OpCodes.Brfalse_S ||
            code.GetOpcode(original[skip + 2]) != OpCodes.Ret || code.GetOpcode(original[skip + 3]) != OpCodes.Ldloc_0)
            throw UnexpectedTankTargetInstructions(method);

        var combat = original[skip + 3];
        var resume = generator.DefineLabel();
        code.InsertBefore(combat,
        [
            code.New(OpCodes.Call, TankCallback(nameof(ShouldPauseWrathCombat))),
            code.New(OpCodes.Brfalse, resume),
            code.New(OpCodes.Ret),
        ]);
        code.GetLabels(combat).Add(resume);
    }

    private static void RewriteInitialSelection(TankTargetInstructions code, object[] original, MethodBase method,
        ILGenerator generator, bool area)
    {
        var resume = generator.DefineLabel();
        object anchor;
        var prefix = new List<object>();
        if (area)
        {
            var pause = Array.FindIndex(original, instruction =>
                code.CallsVirtual(instruction, "WrathCombo.AutoRotation.AutoRotationConfigIPCWrapper", "get_PauseWhenNoTarget"));
            if (pause < 0 || code.GetOpcode(original[pause + 1]) != OpCodes.Brfalse_S ||
                code.GetOpcode(original[pause + 2]) != OpCodes.Ldc_I4_1 || code.GetOpcode(original[pause + 3]) != OpCodes.Ret)
                throw UnexpectedTankTargetInstructions(method);

            // This early true prevents Wrath from trying its single-target rotation. Yield only for a known LOS fallback.
            anchor = original[pause + 2];
            prefix.Add(code.New(OpCodes.Ldloc_S, (byte)4));
            prefix.Add(code.New(OpCodes.Brtrue, resume));
        }
        else
        {
            var getTarget = Array.FindIndex(original, instruction => code.Calls(instruction, AutoRotationHelperName, "GetSingleTarget"));
            if (getTarget < 0 || code.GetOpcode(original[getTarget + 1]) != OpCodes.Stloc_1 ||
                code.GetOpcode(original[getTarget + 2]) != OpCodes.Ldloc_1)
                throw UnexpectedTankTargetInstructions(method);

            anchor = original[getTarget + 2];
        }

        prefix.AddRange(LoadHealFlag(code, method));
        prefix.Add(code.New(OpCodes.Brtrue, resume));
        prefix.Add(code.New(OpCodes.Ldarg_0));
        if (area)
        {
            prefix.Add(code.New(OpCodes.Call, TankCallback(nameof(ShouldYieldWrathAreaWithoutTarget))));
            prefix.Add(code.New(OpCodes.Brfalse, resume));
            prefix.Add(code.New(OpCodes.Ldc_I4_0));
            prefix.Add(code.New(OpCodes.Ret));
        }
        else
        {
            prefix.Add(code.New(OpCodes.Ldarg_3));
            prefix.Add(code.New(OpCodes.Ldloc_1));
            prefix.Add(code.New(OpCodes.Call, TankCallback(nameof(SelectWrathInitialTarget))));
            prefix.Add(code.New(OpCodes.Stloc_1));
        }
        code.InsertBefore(anchor, prefix);
        code.GetLabels(anchor).Add(resume);
    }

    private static object[] LoadHealFlag(TankTargetInstructions code, MethodBase original)
    {
        var autoAction = original.GetParameters()[2].ParameterType.GetField("AutoAction");
        var isHeal = autoAction?.FieldType.GetField("IsHeal");
        if (autoAction == null || isHeal?.FieldType != typeof(bool))
            throw UnexpectedTankTargetInstructions(original);
        return [code.New(OpCodes.Ldarg_2), code.New(OpCodes.Ldfld, autoAction), code.New(OpCodes.Ldfld, isHeal)];
    }

    private static InvalidOperationException UnexpectedTankTargetInstructions(MethodBase method) =>
        new($"WrathCombo {method.Name} 的选敌指令与已验证版本不一致。");

    private sealed class TankTargetInstructions
    {
        private readonly FieldInfo opcode;
        private readonly FieldInfo operand;
        private readonly FieldInfo labels;
        private readonly FieldInfo blocks;
        private readonly ConstructorInfo constructor;

        internal TankTargetInstructions(IEnumerable instructions)
        {
            var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", throwOnError: true)!;
            opcode = instruction.GetField("opcode")!;
            operand = instruction.GetField("operand")!;
            labels = instruction.GetField("labels")!;
            blocks = instruction.GetField("blocks")!;
            constructor = instruction.GetConstructor([typeof(OpCode), typeof(object)])!;
            List = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(instruction))!;
            foreach (var item in instructions)
                List.Add(item);
        }

        internal IList List { get; }
        internal OpCode GetOpcode(object instruction) => (OpCode)opcode.GetValue(instruction)!;
        internal object? GetOperand(object instruction) => operand.GetValue(instruction);
        internal IList GetLabels(object instruction) => (IList)labels.GetValue(instruction)!;
        internal object New(OpCode operation, object? value = null) => constructor.Invoke([operation, value]);
        internal void ReplaceCall(object instruction, MethodInfo method)
        {
            opcode.SetValue(instruction, OpCodes.Call);
            operand.SetValue(instruction, method);
        }

        internal bool Calls(object instruction, string type, string member) => GetOpcode(instruction) == OpCodes.Call &&
            GetOperand(instruction) is MethodInfo method && method.Name == member && method.DeclaringType?.FullName == type;

        internal bool CallsVirtual(object instruction, string type, string member) => GetOpcode(instruction) == OpCodes.Callvirt &&
            GetOperand(instruction) is MethodInfo method && method.Name == member && method.DeclaringType?.FullName == type;

        internal bool LoadsField(object instruction, string type, string member) => GetOpcode(instruction) == OpCodes.Ldsfld &&
            GetOperand(instruction) is FieldInfo field && field.Name == member && field.DeclaringType?.FullName == type;

        internal bool UsesLocal(object instruction, OpCode operation, int index) =>
            GetOpcode(instruction) == operation && (GetOperand(instruction) switch
            {
                LocalVariableInfo variable => variable.LocalIndex == index,
                IConvertible value => value.ToInt32(null) == index,
                _ => false,
            });

        internal void InsertBefore(object anchor, IReadOnlyList<object> added)
        {
            if (((IList)blocks.GetValue(anchor)!).Count != 0)
                throw new InvalidOperationException("WrathCombo 的选敌指令包含未验证的异常处理边界。");
            var oldLabels = GetLabels(anchor);
            var newLabels = GetLabels(added[0]);
            foreach (var label in oldLabels)
                newLabels.Add(label);
            oldLabels.Clear();
            var index = List.IndexOf(anchor);
            foreach (var instruction in added)
                List.Insert(index++, instruction);
        }
    }
}
