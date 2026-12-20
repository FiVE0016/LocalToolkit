using System.Reflection;
using System.Reflection.Emit;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter
{
    private const string AllianceRaiseOwner = "local.localtoolkit.wrath-alliance-raise";
    private TargetHarmonyPatch? allianceRaisePatch;
    private bool allianceRaiseBindingFailed;
    private long nextRaiseWarning;
    private (long At, uint Player, uint Job, uint Territory) raiseFilter;

    private bool AllianceRaiseEnabled => preferences.Current.AllianceHealing && preferences.Current.AllianceRaise;

    private void RefreshAllianceRaise(Assembly assembly)
    {
        if (!AllianceRaiseEnabled)
        {
            if (allianceRaisePatch != null || allianceRaiseBindingFailed) ReleaseAllianceRaise();
            return;
        }
        if (allianceRaisePatch != null || allianceRaiseBindingFailed) return;
        try
        {
            var patch = CreateAllianceRaisePatch(assembly);
            patch.Install(asTranspiler: true);
            allianceRaisePatch = patch;
        }
        catch (Exception error)
        {
            allianceRaiseBindingFailed = true;
            WarnAllianceRaise(error);
        }
    }

    private void ReleaseAllianceRaise()
    {
        var patch = allianceRaisePatch;
        allianceRaisePatch = null;
        allianceRaiseBindingFailed = false;
        raiseFilter = default;
        try { patch?.Remove(); }
        catch (Exception error) { WarnAllianceRaise(error); }
    }

    private void WarnAllianceRaise(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextRaiseWarning) return;
        nextRaiseWarning = now + 10000;
        try { log.Warning("[跨小队复活] 协调接口暂不可用，沿用 WrathCombo 原复活规则。{Error}", DiagnosticPrivacy.Error(error)); }
        catch (Exception) { /* A disconnected logger must not interrupt Wrath's own raise check. */ }
    }

    private static TargetHarmonyPatch CreateAllianceRaisePatch(Assembly assembly)
    {
        if (assembly.GetName() is not { Name: "WrathCombo", Version: { } version } ||
            version != new Version(1, 0, 4, 29) || assembly.ManifestModule.ModuleVersionId != SupportedTankTargetModule)
            throw new NotSupportedException("未验证的 WrathCombo 复活接口。");
        var controller = assembly.GetType(AutoRotationControllerName, throwOnError: true)!;
        var member = assembly.GetType("WrathCombo.CustomComboNS.Functions.WrathPartyMember", throwOnError: true)!;
        var check = controller.GetMethod("CheckRezTarget", BindingFlags.Static | BindingFlags.NonPublic, [member])!;
        if (check.ReturnType != typeof(bool) || check.GetMethodBody()?.GetILAsByteArray()?.Length != 216)
            throw UnexpectedTankTargetInstructions(check);
        return new(check, TankCallback(nameof(CreateTankTargetTranspiler)), AllianceRaiseOwner);
    }

    // False sends Wrath through its own GetPartyMembers() test. Other checks (time dead,
    // range, raise already offered, etc.) and the effective IPC settings stay untouched.
    private static void RewriteAllianceRaise(TankTargetInstructions code, object[] original, MethodBase method)
    {
        var getter = Array.FindIndex(original, i => code.CallsVirtual(i,
            "WrathCombo.AutoRotation.HealerSettingsIPCWrapper", "get_AutoRezOutOfParty"));
        if (getter < 0 || getter + 3 >= original.Length || code.GetOpcode(original[getter + 1]) != OpCodes.Brtrue_S ||
            code.GetOpcode(original[getter + 2]) != OpCodes.Ldc_I4_1 ||
            !code.Calls(original[getter + 3], ComboFunctionsName, "GetPartyMembers"))
            throw UnexpectedTankTargetInstructions(method);
        code.InsertBefore(original[getter + 1], [code.New(OpCodes.Call, TankCallback(nameof(AllowWrathOutOfParty)))]);
    }

    private static bool AllowWrathOutOfParty(bool enabled) => enabled && !CoordinateAllianceRaise(null);

    // Installing a patch is insufficient evidence that Wrath used it. Only dispatch an
    // extra raise after seeing this binding actually restrict Wrath to our own party.
    internal static bool CanRaiseAlliance(WrathAllianceHealing rotation) => CoordinateAllianceRaise(rotation);

    private static bool CoordinateAllianceRaise(WrathAllianceHealing? dispatch)
    {
        var adapter = Volatile.Read(ref active);
        if (adapter == null || adapter.disposed || adapter.allianceRaisePatch is not { Installed: true } patch ||
            !adapter.framework.IsInFrameworkUpdateThread)
            return false;
        try
        {
            if (!adapter.AllianceRaiseEnabled || adapter.wrath is not { } binding || patch.Assembly != binding.Assembly ||
                adapter.borrowedTarget?.Invoke() == true || adapter.PartySupport?.CanCoordinateAlliance() != true ||
                adapter.objects.LocalPlayer is not { IsDead: false, EntityId: > 0 } player ||
                player.ClassJob.RowId is not (24 or 28 or 33 or 40) || !binding.Alliance.CanCoordinateRaise(player.ClassJob.RowId))
            {
                adapter.raiseFilter = default;
                return false;
            }
            var now = Environment.TickCount64;
            if (dispatch == null)
            {
                adapter.raiseFilter = (now, player.EntityId, player.ClassJob.RowId, adapter.client.TerritoryType);
                return true;
            }
            var seen = adapter.raiseFilter;
            return ReferenceEquals(dispatch, binding.Alliance) && seen.Player == player.EntityId &&
                seen.Job == player.ClassJob.RowId && seen.Territory == adapter.client.TerritoryType &&
                now - seen.At is >= 0 and <= 5000;
        }
        catch (Exception error)
        {
            adapter.raiseFilter = default;
            adapter.WarnAllianceRaise(error);
            return false;
        }
    }
}
