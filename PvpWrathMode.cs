using System.Collections;
using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// Wrath 1.0.4.29 updates FilteredCombos on zone changes, but normally rebuilds
// GetJobAutorots only on job change/first run. Both writers share the same
// LastActionInvokeFor dictionary. Use Wrath's own rebuild routines, never
// change presets, leases, action requests or the shared button dictionary.
internal sealed class PvpWrathMode
{
    private sealed record Binding(Assembly Assembly, FieldInfo Active, Action RefreshManual,
        Action RefreshAuto, Func<uint, uint> Original, Dictionary<uint, uint> Buttons);

    private Binding? binding;
    private bool? previous;
    private uint lastJob;
    private long nextCheck, retryAt;
    internal Dictionary<uint, uint>? Buttons => binding?.Buttons;
    internal int Corrections { get; private set; }
    internal int LastForeign { get; private set; }
    internal void ZoneChanged() => nextCheck = 0;
    internal static bool ShouldRefresh(bool? previous, bool pvp, uint lastJob, uint job, int foreign) =>
        foreign > 0 || (previous ?? false) != pvp || pvp && lastJob != job;

    internal static int CountForeign(IDictionary active, bool pvp)
    {
        int count = 0;
        foreach (DictionaryEntry pair in active)
        {
            if (pair.Value is not true || pair.Key is not Enum key) continue;
            var field = key.GetType().GetField(key.ToString(), BindingFlags.Static | BindingFlags.Public);
            if (field == null) continue;
            var isPvp = field.CustomAttributes.Any(a =>
                a.AttributeType.FullName == "WrathCombo.Attributes.PvPCustomComboAttribute");
            if (isPvp != pvp) ++count;
        }
        return count;
    }

    private static Binding? Bind(Assembly assembly)
    {
        const BindingFlags all = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        var plugin = assembly.GetType("WrathCombo.WrathCombo", true)!;
        var presets = assembly.GetType("WrathCombo.Window.Functions.Presets", true)!;
        var searchType = assembly.GetType("WrathCombo.Services.IPC.Search", true)!;
        var replacerType = assembly.GetType("WrathCombo.Core.ActionReplacer", true)!;
        var service = assembly.GetType("WrathCombo.Services.Service", true)!;
        var refreshAuto = searchType.GetMethod("UpdateActiveJobPresets", all, Type.EmptyTypes)!;
        var refreshManual = replacerType.GetMethod("UpdateFilteredCombos", all, Type.EmptyTypes)!;
        var original = replacerType.GetMethod("OriginalHook", all, [typeof(uint)])!;
        var active = presets.GetField("<GetJobAutorots>k__BackingField", all);
        if (active == null || !typeof(IDictionary).IsAssignableFrom(active.FieldType) ||
            !PluginCompatibility.MatchesMethods(assembly, refreshAuto, refreshManual, original,
                presets.GetProperty("GetJobAutorots", all)!.GetMethod!,
                replacerType.GetMethod("GetAdjustedActionDetour", all)!,
                assembly.GetType("WrathCombo.AutoRotation.AutoRotationController+AutoRotationHelper", true)!
                    .GetMethod("InvokeCombo", all)!))
            throw new NotSupportedException("Wrath mode contract changed");
        var owner = plugin.GetField("P", all)!.GetValue(null);
        if (owner == null || plugin.GetField("IPCSearch", all)!.GetValue(owner) is not { } search ||
            service.GetProperty("ActionReplacer", all)!.GetValue(null) is not { } replacer ||
            replacerType.GetField("LastActionInvokeFor", all)!.GetValue(replacer) is not Dictionary<uint, uint> cache)
            return null;
        return new(assembly, active, refreshManual.CreateDelegate<Action>(replacer),
            refreshAuto.CreateDelegate<Action>(search), original.CreateDelegate<Func<uint, uint>>(replacer), cache);
    }

    internal void Reset()
    {
        binding = null;
        previous = null;
        nextCheck = retryAt = lastJob = 0;
    }

    // Framework thread only, after the territory and the player's job become
    // available. The first PvE tick after PvP must also rebuild an empty list.
    internal void Update(IDalamudPluginInterface pi, IPluginLog log, long now, bool pvp, uint job)
    {
        if (job == 0 || now < retryAt || now < nextCheck && previous == pvp && job == lastJob) return;
        nextCheck = now + 1500;
        try
        {
            if (binding != null && pi.GetPlugin(binding.Assembly) is not { IsLoaded: true })
                binding = null;
            if (binding == null)
            {
                var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
                    a.GetName() is { Name: "WrathCombo", Version: { Major: 1, Minor: 0, Build: 4, Revision: 29 } } &&
                    pi.GetPlugin(a) is { IsLoaded: true });
                retryAt = now + 2500;
                if (loaded == null || (binding = Bind(loaded)) == null) return;
                retryAt = 0;
                previous = null;
            }
            var count = binding.Active.GetValue(null) is IDictionary old ? CountForeign(old, pvp) : 0;
            if (ShouldRefresh(previous, pvp, lastJob, job, count))
            {
                var before = binding.Buttons.GetValueOrDefault(PvpTargetPolicy.SingleTarget);
                binding.RefreshManual();
                binding.RefreshAuto();
                var active = (IDictionary)binding.Active.GetValue(null)!;
                LastForeign = CountForeign(active, pvp);
                if (count > 0 && LastForeign == 0) ++Corrections;
                log.Information("[PvP] Wrath 模式同步 {Mode} 职业{Job} 异模式预设{Before}→{After} 生效{Active} 刷新前单体缓存技能{Skill}。",
                    pvp ? "PvP" : "PvE", job, count, LastForeign, active.Count, before);
            }
            else if (previous == null)
                log.Information("[PvP] Wrath 模式检查就绪，当前 PvE，未发现异模式预设。");
            lastJob = job;
            previous = pvp;
        }
        catch (Exception ex)
        {
            Reset();
            retryAt = now + 30000;
            log.Warning("[PvP] Wrath 模式同步暂不可用。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }

    internal uint Native(IDalamudPluginInterface pi, uint button)
    {
        if (button is 0 or >= PvpTargetPolicy.SingleTarget || previous != true || binding == null ||
            pi.GetPlugin(binding.Assembly) is not { IsLoaded: true }) return 0;
        try { return binding.Original(button); }
        catch { return 0; }
    }
}
