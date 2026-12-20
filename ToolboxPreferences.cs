using Dalamud.Configuration;

namespace LocalToolkit;

public sealed class Configuration : IPluginConfiguration
{
    internal const int CurrentVersion = 18;

    public int Version { get; set; } = CurrentVersion;
    public HashSet<string> FavoriteTools { get; set; } = new(StringComparer.Ordinal);
    public bool AutoHideOrderHotbar { get; set; }
    public bool AutoRetryRepositories { get; set; }
    public bool LauncherShowNames { get; set; } = true;
    public bool AutoFillPluginIcons { get; set; } = true;
    public bool PauseBossTargetInPvp { get; set; } = true;
    public bool BossFollowSelfOnLogin { get; set; }
    public bool ManualTargetPriority { get; set; }
    public bool PartySupportPriority { get; set; }
    public bool ReserveRaiseSwiftcast { get; set; }
    public bool? ManageRaiseSwiftcast { get; set; }
    public Dictionary<string, RaiseSetting> RaiseSettings { get; set; } = new(StringComparer.Ordinal);
    public bool AllianceHealing { get; set; }
    public bool AllianceCleanse { get; set; } = true;
    public bool AllianceRaise { get; set; } = true;
    public bool AllianceExtraHeals { get; set; } = true;
    public bool AllianceHealToFull { get; set; } = true;
    public int AllianceHealingThreshold
    {
        get;
        set => field = Math.Clamp(value, 1, 100);
    } = 50;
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
    public bool PvpExecute { get; set; }
    public bool PvpAvoidGuarded { get; set; } = true;
    public bool PvpManualGuard { get; set; }
    public bool PvpBurstAfterGuard { get; set; } = true;
    public bool PvpPredictGuard { get; set; }
    public bool PvpFastCadence { get; set; }
    public bool PvpSmartFocus { get; set; }
    public bool PvpSmartBurst { get; set; }
    public bool PvpSmartLimit { get; set; }
    public bool PvpEnemyWatch { get; set; }
    public bool PvpRetreat { get; set; }
    public bool PvpRadar { get; set; }
    public RadarStyle PvpRadarStyle
    {
        get;
        set => field = value is RadarStyle.Side or RadarStyle.Compact ? value : RadarStyle.Classic;
    }
    public PvpRadarColors PvpRadarColors
    {
        get;
        set => field = value ?? new();
    } = new();
    public int PvpRadarSize { get; set; } = 100;
    public bool PvpRadarLocked { get; set; } = true;
    public float PvpRadarX { get; set; } = 100;
    public float PvpRadarY { get; set; } = 45;
    public float PvpRadarAngle { get; set; }
    public bool PvpRadarFollowCamera { get; set; }
    public int PvpRadarRangeOffset
    {
        get;
        set => field = Math.Clamp(value, PvpRadarRange.OffsetMin, PvpRadarRange.OffsetMax);
    }
    public Dictionary<uint, int> PvpRadarRanges { get; set; } = [];

    internal bool HasRadarRange(uint job) => PvpRadarRanges != null &&
        PvpRadarRanges.TryGetValue(job, out var meters) && meters is >= PvpRadarRange.Min and <= PvpRadarRange.Max &&
        PvpRadarRange.Jobs.Contains(job);

    internal int RadarRangeFor(uint job, int basicRange = 0) => HasRadarRange(job)
        ? PvpRadarRanges[job]
        : PvpRadarRange.Unified(job, basicRange, PvpRadarRangeOffset);

    internal int RotationOffsetFor(uint job, int basicRange = 0) =>
        PvpRadarRange.ActionOffset(job, basicRange, PvpRadarRangeOffset, HasRadarRange(job) ? PvpRadarRanges[job] : 0);

    internal void SetRadarRange(uint job, int meters, int basicRange = 0)
    {
        if (!PvpRadarRange.Jobs.Contains(job)) return;
        // Presence means independent, even if the saved value happens to
        // equal the native range or the current shared value.
        if (meters is < PvpRadarRange.Min or > PvpRadarRange.Max)
            PvpRadarRanges?.Remove(job);
        else
            (PvpRadarRanges ??= [])[job] = meters;
    }

    internal void RestoreRadarRange(uint job, int basicRange) =>
        SetRadarRange(job, PvpRadarRangeOffset == 0 ? 0 : PvpRadarRange.Default(job, basicRange));

    internal void ResetRadarRanges()
    {
        PvpRadarRangeOffset = 0;
        PvpRadarRanges = [];
    }
    public bool PvpRadarSound { get; set; }
    public bool PvpRadarEnterSound { get; set; } = true;
    public bool PvpRadarExitSound { get; set; } = true;
    public bool PvpRadarStaySound { get; set; } = true;
    public bool PvpRadarIndependentSounds { get; set; }
    public bool PvpRadarSoundVisibleOnly { get; set; }
    internal RadarCue RadarCues => !PvpRadarSound || !PvpRadar || !PvpTacticalHud ? RadarCue.None :
        (PvpRadarEnterSound ? RadarCue.Enter : RadarCue.None) |
        (PvpRadarExitSound ? RadarCue.Exit : RadarCue.None) |
        (PvpRadarStaySound ? RadarCue.Stay : RadarCue.None);
    internal const int RadarSoundCount = 16;
    public int PvpRadarSoundId
    {
        get;
        set => field = value is >= 1 and <= RadarSoundCount ? value : 1;
    } = 1;
    public int PvpRadarExitSoundId
    {
        get;
        set => field = value is >= 1 and <= RadarSoundCount ? value : 2;
    } = 2;
    public int PvpRadarStaySoundId
    {
        get;
        set => field = value is >= 1 and <= RadarSoundCount ? value : 3;
    } = 3;
    public bool PvpTacticalHud { get; set; }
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
    public bool PveAutoAttack { get; set; }
    public bool SkipInvincibleTargets { get; set; } = true;
    public bool SkipHpFloorTargets { get; set; } = true;
    public bool ApproachBlockedTarget { get; set; }
    public bool MarketHover { get; set; }
    public bool MarketSplitQuality { get; set; } = true;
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
    public bool TankHealTiming { get; set; }
    public int HolmgangHealTenths { get; set; } = 25;
    public int LivingDeadHealTenths { get; set; }
    public int WalkingDeadHealTenths { get; set; } = 40;
    public int RebirthHealTenths { get; set; } = 25;
    public int SuperbolideHealTenths { get; set; } = 25;
    public bool WalkingDeadRescue { get; set; } = true;
    public bool LethalInvulnerability { get; set; }
    public bool UnknownTankbusterFallback { get; set; }
    internal const int DefaultTankbusterThreshold = 35;
    public int UnknownTankbusterThreshold
    {
        get;
        set => field = Math.Clamp(value, 1, 100);
    } = DefaultTankbusterThreshold;
    public bool AutoTankStanceOnDutyEntry { get; set; }
    public bool AutoSprint { get; set; }
    public bool AutoSprintOnlyWhenSheathed { get; set; }

    internal Configuration Copy()
    {
        var copy = (Configuration)MemberwiseClone();
        copy.FavoriteTools = new(FavoriteTools ?? [], StringComparer.Ordinal);
        copy.CliffDashDirections = new(CliffDashDirections ?? []);
        copy.PvpRadarRanges = new(PvpRadarRanges ?? []);
        copy.RaiseSettings = new(RaiseSettings ?? [], StringComparer.Ordinal);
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
            if (next.FavoriteTools.Remove("自动复活时保留即刻咏唱"))
                next.FavoriteTools.Add("复活统一管理");
            next.Version = Math.Max(next.Version, Configuration.CurrentVersion);
            change(next);
            save(next);
            Volatile.Write(ref current, next);
        }
    }
}
