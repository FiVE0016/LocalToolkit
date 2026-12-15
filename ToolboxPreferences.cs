using Dalamud.Configuration;

namespace LocalToolkit;

public sealed class Configuration : IPluginConfiguration
{
    internal const int CurrentVersion = 17;

    public int Version { get; set; } = CurrentVersion;
    public bool AutoHideOrderHotbar { get; set; }
    public bool AutoRetryRepositories { get; set; }
    public bool AutoFillPluginIcons { get; set; } = true;
    public bool ManualTargetPriority { get; set; }
    public bool ManualTargetSingleTargetOnly { get; set; }
    public bool UnlockOnTargetDeath { get; set; }
    public bool PauseAutomationWhenSheathed { get; set; } = true;
    public bool CoordinateMovementAndCast { get; set; }
    public bool WrathTankMovementTargeting { get; set; }
    public TwoEnemySingleTargetMode WrathTwoEnemySingleTarget { get; set; }
    public bool SkipInvincibleTargets { get; set; } = true;
    public bool ApproachBlockedTarget { get; set; }
    public bool AutoStoreGlamourOutfits { get; set; }
    public bool AutoStoreCabinetItems { get; set; }
    public bool AutoStoreModifiedCabinetItems { get; set; }
    public bool AutoUseHealingPotions { get; set; }
    public bool AutoUseHealingPotionsInDutyOnly { get; set; }
    public bool PreventIdleLogout { get; set; }
    public bool SkipStartupScreens { get; set; } = true;
    public bool SkipExitCountdown { get; set; } = true;
    public bool BossModChinese { get; set; } = true;
    public bool DailyMaintenance { get; set; }
    public HashSet<string> DisabledTranslations { get; set; } = new(StringComparer.Ordinal);
    public bool ReserveTankInvulnerability { get; set; }
    public bool AutoTankStanceOnDutyEntry { get; set; }
    public bool AutoSprint { get; set; }
    public bool AutoSprintOnlyWhenSheathed { get; set; }

    internal Configuration Copy()
    {
        var copy = (Configuration)MemberwiseClone();
        copy.DisabledTranslations = new(DisabledTranslations ?? [], StringComparer.Ordinal);
        return copy;
    }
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
