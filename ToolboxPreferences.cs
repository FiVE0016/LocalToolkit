using Dalamud.Configuration;

namespace LocalToolkit;

public sealed class Configuration : IPluginConfiguration
{
    internal const int CurrentVersion = 8;

    public int Version { get; set; } = CurrentVersion;
    public bool AutoHideOrderHotbar { get; set; }
    public bool AutoRetryRepositories { get; set; }
    public bool AutoFillPluginIcons { get; set; } = true;
    public bool ManualTargetPriority { get; set; }
    public bool UnlockOnTargetDeath { get; set; }
    public bool PauseAutomationWhenSheathed { get; set; } = true;
    public bool CoordinateMovementAndCast { get; set; }
    public bool WrathTankMovementTargeting { get; set; }
    public bool SkipInvincibleTargets { get; set; } = true;
    public bool ApproachBlockedTarget { get; set; }

    internal Configuration Copy() => (Configuration)MemberwiseClone();
}

internal sealed class ToolboxPreferences(Configuration? initial, Action<Configuration> save)
{
    private readonly object sync = new();
    private Configuration current = initial ?? new Configuration();

    internal Configuration Current => Volatile.Read(ref current);

    internal void Update(Action<Configuration> change)
    {
        lock (sync)
        {
            var next = current.Copy();
            next.Version = Math.Max(next.Version, Configuration.CurrentVersion);
            change(next);
            save(next);
            Volatile.Write(ref current, next);
        }
    }
}
