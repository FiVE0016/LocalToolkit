using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

internal sealed class TankHealManager : IDisposable
{
    private static TankHealManager? active;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private long nextProbe;
    private bool enabled;
    internal readonly ToolboxPreferences Preferences;
    internal readonly TankHealWrath Wrath;
    internal readonly TankHealBoss Boss;

    internal TankHealManager(IDalamudPluginInterface pi, IPluginLog log, ToolboxPreferences preferences,
        IFramework framework, IClientState client, IObjectTable objects)
    {
        this.framework = framework;
        this.client = client;
        this.objects = objects;
        this.log = log;
        Preferences = preferences;
        Wrath = new(pi, log);
        Boss = new(pi, log);
    }

    internal void Update()
    {
        var now = Environment.TickCount64;
        var use = Preferences.Current.TankHealTiming;
        if (use == enabled && now < nextProbe) return;
        nextProbe = now + 2000;
        var changed = enabled != use;
        enabled = use;
        if (use) Volatile.Write(ref active, this);
        else Interlocked.CompareExchange(ref active, null, this);
        Wrath.Update(use);
        Boss.Update(use);
        if (changed)
            log.Information("[坦克无敌治疗] 启用 {Enabled}，{Wrath} {Boss}", enabled, Wrath.Status, Boss.Status);
    }

    internal static bool? Hold(ulong id)
    {
        var owner = Volatile.Read(ref active);
        if (owner == null || !owner.framework.IsInFrameworkUpdateThread || id is 0 or 0xE0000000) return null;
        return Hold(owner.objects.SearchById(id) as IBattleChara);
    }

    internal static bool? Hold(IBattleChara? target)
    {
        var owner = Volatile.Read(ref active);
        if (owner == null || !owner.framework.IsInFrameworkUpdateThread || !owner.client.IsLoggedIn || owner.client.IsPvP ||
            target is not IPlayerCharacter { Address: not 0, IsDead: false, CurrentHp: > 0, MaxHp: > 0 } ally ||
            ally.ClassJob.RowId is not (21 or 32 or 37) ||
            owner.objects.LocalPlayer?.ClassJob.RowId is not (24 or 28 or 33 or 40)) return null;
        var config = owner.Preferences.Current;
        if (!config.TankHealTiming) return null;
        // A status can overlap its successor for one update. The later stage wins.
        bool? held = null;
        int priority = 0;
        foreach (var s in ally.StatusList)
        {
            var rank = s.StatusId switch { 409 or 810 or 1836 => 1, 811 => 2, 3255 => 3, _ => 0 };
            if (rank <= priority) continue;
            var result = Evaluate(config, ally.ClassJob.RowId, s.StatusId, s.RemainingTime, ally.CurrentHp, ally.MaxHp);
            if (result == null) continue;
            held = result;
            priority = rank;
        }
        return held;
    }

    internal static bool? Evaluate(Configuration c, uint job, uint status, float seconds, uint hp, uint max)
    {
        if (!c.TankHealTiming || !float.IsFinite(seconds) || seconds <= 0 || max == 0 || hp == 0) return null;
        var threshold = (job, status) switch
        {
            (21, 409) => c.HolmgangHealTenths,
            (32, 810) => c.LivingDeadHealTenths,
            (32, 811) => c.WalkingDeadHealTenths,
            (32, 3255) => c.RebirthHealTenths,
            (37, 1836) => c.SuperbolideHealTenths,
            _ => (int?)null
        };
        if (threshold == null) return null;
        // Walking Dead is still present until the accumulated healing requirement is met.
        // Remaining HP alone cannot tell us exactly how much healing is outstanding.
        if (status == 811 && c.WalkingDeadRescue && (seconds <= 2.5f ||
            seconds <= 6 && (ulong)hp * 4 <= max)) return false;
        return seconds > Math.Clamp(threshold.Value, 0, 100) / 10f;
    }

    public void Dispose()
    {
        Interlocked.CompareExchange(ref active, null, this);
        try { Wrath.Dispose(); }
        finally { Boss.Dispose(); }
    }
}
