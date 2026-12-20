using System.Reflection;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// These two predicates belong only to Wrath's automatic single-target heal query.
// Leave its HP thresholds, range, line of sight, manual targeting and AoE checks intact.
internal sealed class TankHealWrath(IDalamudPluginInterface pi, IPluginLog log) : IDisposable
{
    private const string Owner = "local.localtoolkit.wrath-tank-healing";
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly Guid Supported = new("484f5386-49db-45ed-99d9-5f49b28999f9");
    private static TankHealWrath? active;
    private Assembly? provider;
    private TargetHarmonyPatch? filter, priority;
    private long nextWarning;
    private bool disposed;

    internal string Status { get; private set; } = "WrathCombo 沿用原治疗规则。";

    internal void Update(bool enabled)
    {
        if (disposed) return;
        if (!enabled)
        {
            Release();
            Status = "WrathCombo 沿用原治疗规则。";
            return;
        }
        try
        {
            if (provider != null && pi.GetPlugin(provider) is { IsLoaded: true }) return;
            Release();
            if (!WrathApiContract.TryGet(pi, out var api))
            {
                Status = "等待 WrathCombo 加载。";
                return;
            }
            Attach(api.Plugin);
            Status = "WrathCombo 自动单体治疗已接入。";
        }
        catch (Exception error)
        {
            // A changed build should not be patched again every two seconds.
            var failed = provider;
            Release();
            provider = failed;
            Status = "WrathCombo 接口未适配，沿用原治疗规则。";
            Warn(error);
        }
    }

    private void Attach(Assembly assembly)
    {
        provider = assembly;
        if (assembly.GetName() is not { Name: "WrathCombo", Version: { } version } ||
            version != new Version(1, 0, 4, 29) || assembly.ManifestModule.ModuleVersionId != Supported)
            throw new NotSupportedException("未验证的 WrathCombo 单体治疗接口。");
        var type = assembly.GetType("WrathCombo.AutoRotation.AutoRotationController+HealerTargeting", true)!;
        var targets = type.GetMethod("HealTargets", PrivateStatic, Type.EmptyTypes)!;
        var immune = type.GetMethod("TargetHasImmortality", PrivateStatic, [typeof(IBattleChara)])!;
        var invuln = type.GetMethod("TargetHasTrueInvuln", PrivateStatic, [typeof(IBattleChara)])!;
        if (PluginCompatibility.Fingerprint(targets) != "A01C8CA36C1C6CF910E83A424BBA51AE3003AAC64CB798FFDAB092C2E9DF5FAF" ||
            PluginCompatibility.Fingerprint(immune) != "99D2F3FC733700F43ADC6DCEA9FC8459B49FE07637469CE367240F2726F6AA47" ||
            PluginCompatibility.Fingerprint(invuln) != "75DBE16DF1A86EE2361527E09B217C4B1E0D3B3BC56273AF5B6BCA77B4A9DCCE")
            throw new NotSupportedException("WrathCombo 单体治疗条件已变化。");

        filter = new(immune, typeof(TankHealWrath).GetMethod(nameof(Filter), PrivateStatic)!, Owner);
        priority = new(invuln, typeof(TankHealWrath).GetMethod(nameof(Priority), PrivateStatic)!, Owner);
        filter.Install();
        priority.Install();
        // Both hooks must be live before overriding either half of the query.
        Volatile.Write(ref active, this);
    }

    private static bool Filter(IBattleChara? __0, ref bool __result) => Handle(__0, false, ref __result);
    private static bool Priority(IBattleChara? __0, ref bool __result) => Handle(__0, true, ref __result);

    private static bool Handle(IBattleChara? target, bool ordering, ref bool result)
    {
        var owner = Volatile.Read(ref active);
        if (owner == null || target == null) return true;
        try
        {
            // Only Superbolide is managed here. Keep Hallowed Ground's own sort rule.
            if (ordering && target.ClassJob.RowId != 37) return true;
            return UseOriginal(TankHealManager.Hold(target), ordering, ref result);
        }
        catch (Exception error)
        {
            owner.Warn(error);
            return true;
        }
    }

    private static bool UseOriginal(bool? hold, bool ordering, ref bool result)
    {
        if (!hold.HasValue) return true;
        // When released, the target must compete by HP again, without a second
        // five-second Superbolide penalty. A held player was already filtered out.
        result = !ordering && hold.Value;
        return false;
    }

    private void Release()
    {
        Interlocked.CompareExchange(ref active, null, this);
        provider = null;
        try { priority?.Remove(); } catch (Exception error) { Warn(error); }
        try { filter?.Remove(); } catch (Exception error) { Warn(error); }
        priority = filter = null;
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning) return;
        nextWarning = now + 30000;
        try { log.Warning("[坦克治疗] WrathCombo 接口异常，保留原有判断。{Error}", DiagnosticPrivacy.Error(error)); }
        catch (Exception) { }
    }

    public void Dispose()
    {
        disposed = true;
        Release();
    }
}
