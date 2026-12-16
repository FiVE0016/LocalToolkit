using Dalamud.Configuration;

namespace LocalToolkit;

public sealed class Configuration : IPluginConfiguration
{
    internal const int CurrentVersion = 18;

    public int Version { get; set; } = CurrentVersion;
    public HashSet<string> FavoriteTools { get; set; } = new(StringComparer.Ordinal);
    public bool AutoHideOrderHotbar { get; set; }
    public bool AutoRetryRepositories { get; set; }
    public bool AutoFillPluginIcons { get; set; } = true;
    public bool PauseBossTargetInPvp { get; set; } = true;
    public bool BossFollowSelfOnLogin { get; set; }
    public bool ManualTargetPriority { get; set; }
    public bool PartySupportPriority { get; set; }
    public bool ManualTargetSingleTargetOnly { get; set; }
    public bool UnlockOnTargetDeath { get; set; }
    public bool PauseAutomationWhenSheathed { get; set; } = true;
    public bool CoordinateMovementAndCast { get; set; }
    public bool MeleePositionals { get; set; }
    public bool MeleePositionalSolo { get; set; } = true;
    public bool MeleePositionalIncludeCleared { get; set; }
    public bool MeleePositionalsInAutoDuty { get; set; } = true;
    public int MeleePositionalLead { get; set; } = 1;
    public int MeleePositionalBuffer { get; set; } = 1;
    public int MeleePositionalJobs { get; set; } = 0b11_1111;
    public bool JobGaugesBehindUi { get; set; }
    public bool QuickPanelOnTop { get; set; }
    public bool AutoAoePosition { get; set; }
    public bool WrathPvpMonkFix { get; set; }
    public bool PvpStartEnabled { get; set; }
    public bool PvpTargeting { get; set; }
    public bool PvpPreferSelected { get; set; }
    public bool PvpFocusFire { get; set; }
    public bool PvpAllSkills { get; set; } = true;
    public bool PvpWhileSheathed { get; set; }
    public bool PvpMachinistAllAttacks { get; set; }
    public bool PvpMachinistStableIcon { get; set; } = true;
    public bool PvpSealRockMount { get; set; }
    public uint PvpSealRockMountId { get; set; }
    public bool PvpSealRockStableIcon { get; set; } = true;
    public bool PvpSummonerLimit { get; set; } = true;
    public bool PvpSummonerComet { get; set; } = true;
    public bool PvpPaladinLimit { get; set; } = true;
    public bool PvpWarriorLimit { get; set; } = true;
    public bool PvpWarriorFrontlinePull { get; set; } = true;
    public bool PvpPractice { get; set; }
    public bool PvpAutoRecuperate { get; set; } = true;
    public int PvpHealThreshold { get; set; } = 65;
    public bool PvpAutoPurify { get; set; } = true;
    public bool PvpAutoGuard { get; set; }
    public int PvpGuardThreshold { get; set; } = 25;
    public bool PvpBurstGuard { get; set; }
    public bool PvpAutoAbilities { get; set; } = true;
    public bool PvpAutoRole { get; set; } = true;
    public bool PvpAutoSprint { get; set; } = true;
    public bool PvpAutoElixir { get; set; } = true;
    public bool CliffGuard { get; set; }
    public bool CliffGuardOutOfCombat { get; set; }
    public bool CliffGuardManual { get; set; }
    public bool CliffGuardDash { get; set; }
    public bool CliffGuardProbe { get; set; } = true;
    public Dictionary<uint, DashDirection> CliffDashDirections { get; set; } = [];

    internal DashDirection DirectionFor(uint action) =>
        CliffDashDirections?.GetValueOrDefault(action) ?? DashDirection.Game;

    public bool WrathTankMovementTargeting { get; set; }
    public TwoEnemySingleTargetMode WrathTwoEnemySingleTarget { get; set; }
    public bool SkipInvincibleTargets { get; set; } = true;
    public bool ApproachBlockedTarget { get; set; }
    public bool AutoBestGearset { get; set; }
    public bool AutoStoreGlamourOutfits { get; set; }
    public bool AutoStoreCabinetItems { get; set; }
    public bool AutoStoreModifiedCabinetItems { get; set; }
    public bool AutoUseHealingPotions { get; set; }
    public bool AutoUseHealingPotionsInDutyOnly { get; set; }
    public bool AutoUseHealingPotionsInCombatOnly { get; set; }
    public bool PreventIdleLogout { get; set; }
    public bool SkipStartupScreens { get; set; } = true;
    public bool HideDeveloperModeNotice { get; set; }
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
        copy.FavoriteTools = new(FavoriteTools ?? [], StringComparer.Ordinal);
        copy.CliffDashDirections = new(CliffDashDirections ?? []);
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
