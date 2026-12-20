using System.Reflection;
using System.Reflection.Emit;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private TargetHarmonyPatch? raiseSwiftcastPatch;
    private bool raiseSwiftcastFailed;

    internal string RaiseSwiftcastStatus => !RaisePolicy.ReserveWrath(preferences.Current)
        ? "WrathCombo 自动复活沿用原生优先即刻规则。"
        : raiseSwiftcastPatch?.Installed == true ? "WrathCombo 自动复活已保留即刻。"
        : raiseSwiftcastFailed ? "WrathCombo 自动复活接口不可用，仍按原插件处理。"
        : "等待接入 WrathCombo 自动复活。";

    // Wrath also raises when cross-party assistance and target coordination are off.
    private void RefreshRaiseSwiftcast(Assembly assembly)
    {
        if (!RaisePolicy.ReserveWrath(preferences.Current))
        {
            if (raiseSwiftcastPatch != null || raiseSwiftcastFailed) ReleaseRaiseSwiftcast();
            return;
        }
        if (raiseSwiftcastPatch != null || raiseSwiftcastFailed) return;
        try
        {
            var patch = CreateReserveRaiseSwiftcastPatch(assembly);
            patch.Install(asTranspiler: true);
            raiseSwiftcastPatch = patch;
            log.Information("[自动复活] 已接入 WrathCombo，跳过复活前的即刻咏唱，跨队复活同样保留即刻。");
        }
        catch (Exception error)
        {
            raiseSwiftcastFailed = true;
            log.Warning("[自动复活] 无法接入 WrathCombo，保留其原有复活规则。{Error}", DiagnosticPrivacy.Error(error));
        }
    }

    private void ReleaseRaiseSwiftcast()
    {
        var patch = raiseSwiftcastPatch;
        raiseSwiftcastPatch = null;
        raiseSwiftcastFailed = false;
        try { patch?.Remove(); }
        catch (Exception error) { log.Warning("[自动复活] 解除即刻咏唱保护失败。{Error}", DiagnosticPrivacy.Error(error)); }
    }

    private static TargetHarmonyPatch CreateReserveRaiseSwiftcastPatch(Assembly assembly)
    {
        if (assembly.GetName() is not { Name: "WrathCombo", Version: { } version } ||
            version != new Version(1, 0, 4, 29) || assembly.ManifestModule.ModuleVersionId != SupportedTankTargetModule)
            throw new NotSupportedException("未验证的 WrathCombo 自动复活接口。");
        var controller = assembly.GetType(AutoRotationControllerName, true)!;
        var rez = controller.GetMethod("RezParty", BindingFlags.Static | BindingFlags.NonPublic, Type.EmptyTypes)!;
        if (rez.ReturnType != typeof(void) || rez.GetMethodBody()?.GetILAsByteArray()?.Length != 1132)
            throw UnexpectedTankTargetInstructions(rez);
        return new(rez, TankCallback(nameof(CreateTankTargetTranspiler)), "local.localtoolkit.wrath-raise-swiftcast");
    }

    // Variant Raise, red mage and the regular raise path each test ActionReady(7561, false, false).
    // Take their existing fallback. Blocking UseAction later would skip the raise itself.
    private static void RewriteRaiseSwiftcast(TankTargetInstructions code, object[] original, MethodBase method)
    {
        var ready = method.DeclaringType!.Assembly.GetType(ComboFunctionsName, true)!
            .GetMethod("ActionReady", BindingFlags.Static | BindingFlags.Public,
                [typeof(uint), typeof(bool), typeof(bool)])!;
        var calls = new List<object>(3);
        for (var i = 3; i + 1 < original.Length; ++i)
        {
            if (code.GetOpcode(original[i]) == OpCodes.Call && ready.Equals(code.GetOperand(original[i])) &&
                code.GetOpcode(original[i - 3]) == OpCodes.Ldc_I4 &&
                code.GetOperand(original[i - 3]) is int action && action == AllianceSupportPolicy.Swiftcast &&
                code.GetOpcode(original[i - 2]) == OpCodes.Ldc_I4_0 &&
                code.GetOpcode(original[i - 1]) == OpCodes.Ldc_I4_0 &&
                code.GetOpcode(original[i + 1]) == OpCodes.Brfalse_S)
                calls.Add(original[i]);
        }
        if (ready.ReturnType != typeof(bool) || calls.Count != 3)
            throw UnexpectedTankTargetInstructions(method);
        var skip = TankCallback(nameof(SkipRaiseSwiftcast));
        foreach (var call in calls) code.ReplaceCall(call, skip);
    }

    private static bool SkipRaiseSwiftcast(uint actionId, bool recastCheck, bool castCheck) => false;
}
