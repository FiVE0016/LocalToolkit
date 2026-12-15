using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;

namespace LocalToolkit;

internal sealed partial class WrathComboChinese
{
    // Read Wrath's active UI culture at the point of display. A language switch needs no unpatch/repatch.
    private static string SelectText(string source, string translated, CultureInfo? language) =>
        ResourceTranslation.IsSimplified(language ?? CultureInfo.CurrentUICulture) ? translated : source;

    private static string? DisplayText(string? source, CultureInfo? language) =>
        source != null && Display.TryGetValue(source, out var translated)
            ? SelectText(source, translated, language) : source;

    // Use the verified Harmony already loaded by Dalamud. Never intercept the shared ImGui API.
    private static DynamicMethod CreateDisplayPatch(MethodBase original)
    {
        var instruction = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var sequence = typeof(IEnumerable<>).MakeGenericType(instruction);
        var method = new DynamicMethod("LocalizeWrathComboScreen", sequence, [sequence, typeof(MethodBase)],
            typeof(WrathComboChinese).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldstr, PluginCompatibility.Fingerprint(original));
        il.Emit(OpCodes.Call, typeof(WrathComboChinese).GetMethod(nameof(RewriteDisplay), Callback)!);
        il.Emit(OpCodes.Castclass, sequence);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private static IEnumerable RewriteDisplay(IEnumerable instructions, MethodBase original, string hash)
    {
        var screen = Screens[hash];
        var plugin = original.Module.Assembly;
        var field = LanguageField(plugin);
        var cultureOp = field == null ? OpCodes.Call : OpCodes.Ldsfld;
        MemberInfo culture = (MemberInfo?)field ?? plugin.GetType(LanguageSource, true)!.GetProperty("Culture", Members)!.GetMethod!;
        var select = typeof(WrathComboChinese).GetMethod(nameof(SelectText), Callback)!;
        var display = typeof(WrathComboChinese).GetMethod(nameof(DisplayText), Callback)!;
        var type = TargetHarmonyPatch.GetAssembly().GetType("HarmonyLib.CodeInstruction", true)!;
        var opcode = type.GetField("opcode")!;
        var operand = type.GetField("operand")!;
        var make = type.GetConstructor([typeof(OpCode), typeof(object)])!;
        var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        void Emit(OpCode op, object? value = null) => result.Add(make.Invoke([op, value]));
        var code = instructions.Cast<object>().ToArray();
        var literals = 0;
        var dynamicText = 0;
        for (var i = 0; i < code.Length; i++)
        {
            var item = code[i];
            result.Add(item);
            var op = (OpCode)opcode.GetValue(item)!;
            if (op == OpCodes.Ldstr && operand.GetValue(item) is string source &&
                screen.Text.TryGetValue(source, out var translated))
            {
                Emit(OpCodes.Ldstr, translated);
                Emit(cultureOp, culture);
                Emit(OpCodes.Call, select);
                literals++;
            }
            else if (screen.Method == "ShowIPCControlledCombo" && op == OpCodes.Callvirt &&
                     operand.GetValue(item) is MethodInfo { Name: "Replace", DeclaringType.FullName: "System.String" })
            {
                // This is the text after Enum.Parse, when another plugin controls the choice.
                Emit(OpCodes.Ldarg_2); // useDPSVar
                Emit(cultureOp, culture);
                Emit(OpCodes.Call, typeof(WrathComboChinese).GetMethod(nameof(ModeText), Callback)!);
                dynamicText++;
            }
            else if (screen.Method.StartsWith("<ShowIPCControlledCombo>", StringComparison.Ordinal) &&
                     op == OpCodes.Ldnull && i + 2 < code.Length && Equals(opcode.GetValue(code[i + 1]), OpCodes.Ldnull) &&
                     operand.GetValue(code[i + 2]) is MethodInfo { Name: "EnumCombo", IsGenericMethod: true,
                         DeclaringType.FullName: "ECommons.ImGuiMethods.ImGuiEx" } combo)
            {
                // Supply only the optional names argument. The ref value, filter and item order are untouched.
                var mode = combo.GetGenericArguments().Single();
                if (mode.FullName is not ("WrathCombo.API.Enum.DPSRotationMode" or "WrathCombo.API.Enum.HealerRotationMode") ||
                    combo.GetParameters()[3].ParameterType != typeof(IDictionary<,>).MakeGenericType(mode, typeof(string)))
                    throw new InvalidOperationException("WrathCombo 目标模式参数已更改。");
                opcode.SetValue(item, cultureOp);
                operand.SetValue(item, culture);
                Emit(OpCodes.Call, typeof(WrathComboChinese).GetMethod(nameof(ModeNames), Callback)!.MakeGenericMethod(mode));
                dynamicText++;
            }
            else if (screen.Dynamic > 0 && i + 1 < code.Length &&
                     IsDisplayValue(screen, op, operand.GetValue(item), (OpCode)opcode.GetValue(code[i + 1])!,
                         operand.GetValue(code[i + 1])))
            {
                Emit(cultureOp, culture);
                Emit(OpCodes.Call, display);
                dynamicText++;
            }
        }
        if (literals != screen.Literals || dynamicText != screen.Dynamic || literals + dynamicText == 0)
            throw new InvalidOperationException("WrathCombo 界面文字位置与已核对的版本不一致。");
        return result;
    }

    private static bool IsDisplayValue(Screen screen, OpCode op, object? value, OpCode next, object? after)
    {
        // The property names and regular expressions used to build the list must remain in English.
        if (screen.Method == "TargetDisplayNameFromPropertyName")
            return op == OpCodes.Ldloc_0 && next == OpCodes.Ret;
        if (screen.Method == "DrawPvPStatusMultiChoice")
            return op == OpCodes.Ldfld && value is FieldInfo { Name: "Item2" } status &&
                   status.DeclaringType == typeof((ushort, string)) && after is MethodInfo { Name: "AppendFormatted" };
        if (screen.Method.EndsWith("DifficultyMultiChoice", StringComparison.Ordinal))
            return op == OpCodes.Ldsfld && value is FieldInfo { DeclaringType.FullName: "WrathCombo.Data.ContentCheck" } list &&
                   list.FieldType == typeof(string) && list.Name.EndsWith("ContentList", StringComparison.Ordinal);
        // groupName is also a dictionary key. Only measure and draw its translated label.
        if (screen.Method == "DrawCollapseGroup")
            return op == OpCodes.Ldfld && value is FieldInfo { Name: "groupName" } &&
                after is MethodInfo { Name: "op_Implicit", DeclaringType.FullName: "Dalamud.Bindings.ImGui.ImU8String" };
        if (op != OpCodes.Callvirt || value is not MethodInfo getter || getter.ReturnType != typeof(string)) return false;
        if (screen.Method == "DrawRetargetedAttribute")
            return getter.DeclaringType?.FullName == "WrathCombo.Attributes.PossiblyRetargetedAttribute" &&
                   getter.Name == "get_SettingInfo";
        if (getter.DeclaringType?.FullName != "WrathCombo.Native.CustomAction" ||
            getter.Name is not ("get_Name" or "get_Description")) return false;
        // Visible checkbox labels precede ##Custom. The suffix and the numeric action ID stay intact.
        return screen.Method is "DrawUtilityAction" or "DrawReplaceAttribute" or "DrawSettingAction";
    }

    private static string ModeText(string source, bool dps, CultureInfo? language) =>
        ResourceTranslation.IsSimplified(language ?? CultureInfo.CurrentUICulture) ? ModeLabel(source, dps) : source;

    private static string ModeLabel(string name, bool dps) => name switch
    {
        "Manual" => "手动选择",
        "Highest Max" => "最大 HP 最高",
        "Lowest Max" => "最大 HP 最低",
        "Highest Current" => dps ? "当前 HP 数值最高" : "当前 HP 百分比最高",
        "Lowest Current" => dps ? "当前 HP 数值最低" : "当前 HP 百分比最低",
        "Tank Target" => "坦克的目标",
        "Nearest" => "距离最近",
        "Furthest" => "距离最远",
        _ => name
    };

    private static IDictionary<T, string>? ModeNames<T>(CultureInfo? language) where T : struct, Enum =>
        ResourceTranslation.IsSimplified(language ?? CultureInfo.CurrentUICulture) ? ModeLabels<T>.Names : null;

    private static class ModeLabels<T> where T : struct, Enum
    {
        internal static readonly Dictionary<T, string> Names = Enum.GetValues<T>().ToDictionary(key => key,
            key => ModeLabel(key.ToString().Replace('_', ' '), typeof(T).Name == "DPSRotationMode"));
    }
}
