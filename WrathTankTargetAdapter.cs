using System.Globalization;
using System.Numerics;
using System.Reflection;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed partial class WrathTankTargetAdapter : IDisposable
{
    private const uint WrathAcceptedRangeResult = 565;
    private const int MissingEnmity = -1;
    private const int UnknownEnmity = -2;
    private const long PressureWindow = 8_000;
    private static WrathTankTargetAdapter? active;
    private readonly DailyStartup daily;
    private readonly IDalamudPluginInterface pi;
    private readonly ToolboxPreferences preferences;
    private readonly IFramework framework;
    private readonly IClientState client;
    private readonly ICondition condition;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly Func<bool> protectedTarget;
    private readonly Func<bool> automationPaused;
    private readonly ITargetManager? targets;
    private readonly Func<ulong>? manualLock;
    private readonly Func<bool>? borrowedTarget;
    private readonly Action<uint, ulong>? requestApproach;
    private readonly Action<ulong>? preferReachableTarget;
    private readonly Dictionary<ulong, (long LastHit, int PartyHits)> partyPressure = [];
    private IReadOnlyList<TargetHarmonyPatch> patches = [];
    private Assembly? provider;
    private WrathSelection? wrath;
    private long nextProbe;
    private long movingUntil;
    private long nextDecision;
    private long nextWarning;
    private volatile bool disposed;
    private volatile string status = "坦克移动选敌已关闭。";

    internal WrathTankTargetAdapter(DailyStartup daily, IDalamudPluginInterface pi, ToolboxPreferences preferences, IFramework framework,
        IClientState client, ICondition condition, IObjectTable objects, IDataManager data, IPluginLog log,
        Func<bool> protectedTarget, Func<bool> automationPaused, ITargetManager? targets = null,
        Func<ulong>? manualLock = null, Func<bool>? borrowedTarget = null, Action<uint, ulong>? requestApproach = null,
        Action<ulong>? preferReachableTarget = null)
    {
        this.daily = daily;
        this.pi = pi;
        this.preferences = preferences;
        this.framework = framework;
        this.client = client;
        this.condition = condition;
        this.objects = objects;
        this.data = data;
        this.log = log;
        this.protectedTarget = protectedTarget;
        this.automationPaused = automationPaused;
        this.targets = targets;
        this.manualLock = manualLock;
        this.borrowedTarget = borrowedTarget;
        this.requestApproach = requestApproach;
        this.preferReachableTarget = preferReachableTarget;
        Raises = new(pi, log, preferences);
        TankHealing = new(pi, log, preferences, framework, client, objects);
        Emergency = new(preferences, client, condition, objects, framework, log, automationPaused);
        framework.Update += Update;
    }

    internal PartySupport? PartySupport { get; init; }
    internal RaiseCoordinator Raises { get; }
    internal TankHealManager TankHealing { get; }
    internal LethalTankGuard Emergency { get; }
    internal bool Enabled => preferences.Current.WrathTankMovementTargeting;
    internal bool ManualSingleTargetOnly => preferences.Current.ManualTargetSingleTargetOnly;
    internal bool InvincibleEnabled => preferences.Current.SkipInvincibleTargets;
    internal bool ApproachEnabled => preferences.Current.ApproachBlockedTarget;
    internal bool CombatAssistanceEnabled => InvincibleEnabled || ApproachEnabled || FloorEnabled;
    private bool NeedsSelection => Enabled || ManualSingleTargetOnly || CombatAssistanceEnabled || preferences.Current.AllianceHealing ||
        (preferences.Current.ManualTargetPriority && preferences.Current.PartySupportPriority) ||
        TwoEnemyMode != TwoEnemySingleTargetMode.Off || preferences.Current.AutoAoePosition;
    private bool AnyEnabled => NeedsSelection || ReserveTankInvulnerability || RaisePolicy.ReserveWrath(preferences.Current);
    internal string Status => status;

    internal void SetEnabled(bool enabled) =>
        SaveSetting(config => config.WrathTankMovementTargeting = enabled);

    internal void SetManualSingleTargetOnly(bool enabled) =>
        SaveSetting(config => config.ManualTargetSingleTargetOnly = enabled);

    internal void SetInvincible(bool enabled) =>
        SaveSetting(config => config.SkipInvincibleTargets = enabled);

    internal void SetApproach(bool enabled) =>
        SaveSetting(config => config.ApproachBlockedTarget = enabled);

    private void SaveSetting(Action<Configuration> change, bool resetTwoEnemy = false) => _ = framework.RunOnFrameworkThread(() =>
    {
        if (disposed) return;
        try
        {
            preferences.Update(change);
            if (resetTwoEnemy) ResetTwoEnemySelection();
            nextProbe = 0;
            nextDecision = 0;
            nextInvincibleCheck = 0;
            if (!AnyEnabled)
            {
                Unbind();
                status = "工具箱选敌协调已关闭。";
            }
            else if (wrath == null)
                status = "正在检查 WrathCombo 的自动选敌接口。";
        }
        catch (Exception error) { Warn(error); }
    });

    private void Update(IFramework _)
    {
        if (disposed) return;
        try { UpdateFloor(daily.Ready); }
        catch (Exception error) { ClearFloor(); Warn(error); }
        Emergency.Update(daily.Ready);
        if (!daily.Ready) return;
        if (!preferences.Current.AutoAoePosition) areaSample = default;

        try
        {
            TankHealing.Update();
            if (Raises.Update()) nextProbe = 0;
            if (!AnyEnabled)
            {
                if (provider != null)
                {
                    Unbind();
                    status = "工具箱选敌协调已关闭。";
                }
                return;
            }
            if (!ReserveTankInvulnerability && (reserveScopePatch != null || reserveBindingFailed))
                ReleaseTankInvulnerabilityProtection();
            if (Enabled) ObserveMovement();
            var now = Environment.TickCount64;
            if (now < nextProbe)
                return;
            nextProbe = now + 2_000;
            if (provider == null || pi.GetPlugin(provider) is not { IsLoaded: true })
            {
                Unbind();
                provider = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(candidate =>
                    candidate.GetName().Name == "WrathCombo" && pi.GetPlugin(candidate) is { IsLoaded: true });
                if (provider == null)
                {
                    status = "等待 WrathCombo 加载。";
                    return;
                }
                Volatile.Write(ref active, this);
            }

            // The reserve scope only needs Run and ActionReady. A change to ExecuteAoE, for
            // example, must not stop protection or make us install unrelated combat hooks.
            RefreshTankInvulnerabilityProtection(provider);
            RefreshRaiseSwiftcast(provider);
            if (!NeedsSelection)
            {
                if (wrath != null) ReleaseTargeting();
                status = "工具箱选敌协调已关闭。";
                return;
            }
            if (patches.Count != 0)
            {
                RefreshAllianceRaise(provider);
                return;
            }

            if (wrath == null)
            {
                wrath = new WrathSelection(provider);
                wrath.BindModeReader(pi);
            }
            patches = CreateTankTargetPatches(provider);
            try
            {
                foreach (var patch in patches)
                    patch.Install(asTranspiler: true);
            }
            catch
            {
                RemoveSelectionPatches();
                throw;
            }
            status = "WrathCombo 选敌协调接口已就绪。";
            log.Information("[战斗选敌] {Status}", status);
            RefreshAllianceRaise(provider);
            if (preferences.Current.AllianceHealing)
                log.Information("[跨小队治疗] 已接入 WrathCombo，外队血量阈值 {Threshold}%，续疗 {Follow}，康复 {Cleanse}，复活 {Raise}，复活协调已加载 {Bound}，更多单体治疗 {Extras}。",
                    preferences.Current.AllianceHealingThreshold, preferences.Current.AllianceHealToFull,
                    preferences.Current.AllianceCleanse, preferences.Current.AllianceRaise,
                    allianceRaisePatch?.Installed == true, preferences.Current.AllianceExtraHeals);
        }
        catch (Exception error)
        {
            // Valid read-only delegates remain usable by BossMod if the Wrath patch fails.
            status = "WrathCombo 自动选敌接口暂不可用，请查看卫月日志。";
            Warn(error);
        }
    }

    private unsafe void ObserveMovement()
    {
        if (!IsPvE())
        {
            movingUntil = 0;
            return;
        }

        var map = AgentMap.Instance();
        if ((map != null && map->IsPlayerMoving) || condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61])
            movingUntil = Environment.TickCount64 + 150;
    }

    private bool IsPvE() => client.IsLoggedIn && !client.IsPvP &&
        !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51];

    private static bool TryResolveTankTarget(Enum mode, ref uint button, ref uint actionId, IBattleChara? current, bool area,
        bool explicitTarget, int minimumAreaTargets, out IBattleChara? selected)
    {
        selected = current;
        var adapter = Volatile.Read(ref active);
        if (adapter == null || adapter.disposed || !adapter.AnyEnabled || !adapter.framework.IsInFrameworkUpdateThread ||
            adapter.wrath is not { } binding)
            return false;

        try
        {
            if (adapter.FloorEnabled && IsDpsMode(mode) && adapter.IsPvE() &&
                (adapter.SkipFloor(current) || current == null && adapter.floor.Locked.Count != 0 && adapter.IsEnemyAction(actionId) ||
                 adapter.FloorInvalidatesArea(binding, actionId, current, area ? minimumAreaTargets : 1)))
            {
                selected = null;
                return true;
            }
            if (!area && adapter.TryChooseTwoEnemyTarget(mode, actionId, current, explicitTarget, out var preferred))
            {
                selected = preferred;
                adapter.NotifyReachable(preferred);
                return preferred.GameObjectId != current?.GameObjectId;
            }

            if (adapter.Enabled && !explicitTarget && IsAutomatic(mode))
            {
                var retargeted = adapter.TrySelect(binding, actionId, current, area, minimumAreaTargets, out selected,
                    out var ranged, out var reachable);
                if (reachable)
                {
                    if (ranged != 0) button = actionId = ranged;
                    adapter.NotifyReachable(selected!);
                    return retargeted;
                }
            }
            return adapter.TryAssistWrath(binding, mode, actionId, current, explicitTarget, minimumAreaTargets, out selected);
        }
        catch (Exception error)
        {
            selected = current;
            adapter.Warn(error);
            return false;
        }
    }

    private static bool IsAutomatic(Enum mode) => DpsModeName(mode) is "Highest_Max" or "Lowest_Max" or
        "Highest_Current" or "Lowest_Current" or "Nearest" or "Furthest";

    private unsafe bool TrySelect(WrathSelection binding, uint actionId, IBattleChara? current, bool area,
        int minimumAreaTargets, out IBattleChara? selected, out uint ranged, out bool reachable)
    {
        selected = current;
        ranged = 0;
        reachable = false;
        if (!IsPvE() || objects.LocalPlayer is not { IsDead: false, Address: not 0 } player ||
            !player.ClassJob.IsValid || player.ClassJob.Value.Role != 1 || protectedTarget() ||
            borrowedTarget?.Invoke() == true || automationPaused() ||
            data.GetExcelSheet<LuminaAction>()?.GetRowOrDefault(actionId) is not
                { CanTargetHostile: true, CanTargetSelf: false, TargetArea: false } action)
            return false;

        var now = Environment.TickCount64;
        var moving = now < movingUntil;
        var stanceActive = TankActions.TryGetStance(player.ClassJob.RowId, out var stance) && TankActions.HasStance(player, stance);
        var actionRange = ActionManager.GetActionRange(actionId);
        var isGcd = action.ActionCategory.RowId is 2 or 3;
        var fallback = (moving || stanceActive) && !area && condition[ConditionFlag.InCombat] && actionRange is > 0 and <= 3
            ? RangedAction(player.ClassJob.RowId) : 0;
        var fallbackReady = fallback != 0 && binding.ActionReady(fallback, false, false);
        var fallbackRange = fallbackReady ? ActionManager.GetActionRange(fallback) : 0;
        var checkAreaCount = minimumAreaTargets > 0 && action.CastType is 2 or 3 or 4;
        var source = (GameObject*)player.Address;
        IBattleChara? best = null;
        IBattleChara? rangedBest = null;
        var bestRank = default(WrathTankTargetRank);
        var rangedRank = default(WrathTankTargetRank);
        var eligible = 0;
        var ui = moving || stanceActive ? UIState.Instance() : null;
        var mayHaveOtherTank = stanceActive && MayHaveOtherPlayerTank(player);
        foreach (var candidate in binding.Candidates())
        {
            if (candidate is not { Address: not 0, IsTargetable: true, IsDead: false, CurrentHp: > 0 } || SkipFloor(candidate))
                continue;
            var distance = binding.Distance(candidate, player);
            if (!float.IsFinite(distance))
                continue;

            var target = (GameObject*)candidate.Address;
            var canUseAction = CanReach(actionId, actionRange, distance, source, target) &&
                (!checkAreaCount || binding.AreaCount(actionId, candidate, true) >= minimumAreaTargets &&
                    !FloorInvalidatesArea(binding, actionId, candidate, minimumAreaTargets));
            if (!canUseAction && fallbackRange <= 0)
                continue;

            var rank = Rank(candidate, player, ui, moving, stanceActive, mayHaveOtherTank, distance, now);
            if (canUseAction)
            {
                ++eligible;
                if (best == null || rank.Precedes(bestRank))
                    (best, bestRank) = (candidate, rank);
            }

            if (fallbackRange > 0 && (moving || rank.Priority > 0) &&
                (rangedBest == null || rank.Precedes(rangedRank)) &&
                CanReach(fallback, fallbackRange, distance, source, target))
                (rangedBest, rangedRank) = (candidate, rank);
        }

        if (rangedBest != null && (best == null || (isGcd && rangedRank.HigherPriorityThan(bestRank))))
        {
            selected = rangedBest;
            ranged = fallback;
            reachable = true;
            ReportDecision(actionId, current, selected, binding, player, moving, eligible, ranged, rangedRank);
            return true;
        }

        selected = best ?? current;
        reachable = best != null;
        ReportDecision(actionId, current, best, binding, player, moving, eligible, 0, bestRank);
        return best != null && best.GameObjectId != current?.GameObjectId;
    }

    private static unsafe bool CanReach(uint action, float actionRange, float distance, GameObject* player, GameObject* target) =>
        ActionManager.CanUseActionOnTarget(action, target) &&
        (ActionManager.GetActionInRangeOrLoS(action, player, target) switch
        {
            0 => true,
            // Wrath also accepts 565. Its candidate list has already checked line of sight.
            WrathAcceptedRangeResult => actionRange > 0 && distance <= actionRange,
            _ => false,
        });

    private static uint RangedAction(uint job) => job switch
    {
        1 or 19 => 24, // Shield Lob
        3 or 21 => 46, // Tomahawk
        32 => 3624,    // Unmend
        37 => 16143,   // Lightning Shot
        _ => 0,
    };

    private unsafe WrathTankTargetRank Rank(IBattleChara enemy, IBattleChara player, UIState* ui, bool moving,
        bool stanceActive, bool mayHaveOtherTank, float distance, long now)
    {
        var enmity = ReadLocalEnmity(enemy.EntityId, ui);
        var engaged = (enemy.StatusFlags & StatusFlags.InCombat) != 0;
        var targetId = enemy.TargetObjectId;
        if (!engaged && enmity == MissingEnmity && targetId is 0 or GameDefaultActionTarget)
            return new(distance, 1, 0);
        if (!stanceActive || !engaged)
            return new(distance, 0, 0);

        var confirmedLeader = ReadSelectedEnmityLeader(enemy.EntityId, ui);
        if (targetId != player.GameObjectId && enmity is >= MissingEnmity and < 100 &&
            objects.SearchById(targetId) is ICharacter { Address: not 0, IsDead: false, CurrentHp: > 0 } recipient &&
            (recipient.StatusFlags & StatusFlags.InCombat) != 0 && IsParty(recipient, ui) &&
            recipient.ClassJob is { IsValid: true, Value.Role: >= 2 and <= 4 } &&
            (confirmedLeader == recipient.EntityId || (confirmedLeader == null && !mayHaveOtherTank && !enemy.IsCasting)))
            return new(distance, 2, 0);

        var risk = moving && enmity == 100 && targetId == player.GameObjectId &&
            (confirmedLeader == null || confirmedLeader == player.EntityId) &&
            partyPressure.TryGetValue(enemy.GameObjectId, out var pressure) && now - pressure.LastHit <= PressureWindow
            ? pressure.PartyHits : 0;
        return new(distance, 0, risk);
    }

    internal static unsafe int ReadLocalEnmity(uint enemyId, UIState* ui)
    {
        if (ui == null)
            return UnknownEnmity;
        var entries = ui->Hater.Haters;
        var count = ui->Hater.HaterCount;
        if (count < 0 || count > entries.Length)
            return UnknownEnmity;
        foreach (ref readonly var entry in entries[..count])
            if (entry.EntityId == enemyId)
                return entry.Enmity is >= 0 and <= 100 ? entry.Enmity : UnknownEnmity;
        return count < entries.Length ? MissingEnmity : UnknownEnmity;
    }

    private static unsafe uint? ReadSelectedEnmityLeader(uint enemyId, UIState* ui)
    {
        if (ui == null || ui->Hate.HateTargetId != enemyId)
            return null;
        var entries = ui->Hate.HateInfo;
        var count = ui->Hate.HateArrayLength;
        if (count == 0)
            return null;
        if (count < 0 || count > entries.Length)
            return 0;

        uint leader = 0;
        var highest = 0;
        foreach (ref readonly var entry in entries[..count])
        {
            if (entry.EntityId is 0 or 0xE0000000 || entry.Enmity < 0)
                return 0;
            if (entry.Enmity > highest)
            {
                (leader, highest) = (entry.EntityId, entry.Enmity);
            }
            else if (entry.Enmity == highest)
                leader = 0;
        }
        return leader;
    }

    private unsafe bool MayHaveOtherPlayerTank(IBattleChara player)
    {
        var group = GroupManager.Instance();
        if (group == null || group->MainGroup.IsAlliance)
            return true;

        var members = group->MainGroup.PartyMembers;
        var count = group->MainGroup.MemberCount;
        if (count > members.Length)
            return true;
        var jobs = data.GetExcelSheet<LuminaClassJob>();
        foreach (ref readonly var member in members[..count])
        {
            if (member.EntityId == player.EntityId)
                continue;
            if (jobs?.GetRowOrDefault(member.ClassJob) is { Role: >= 2 and <= 4 })
                continue;
            if (objects.SearchByEntityId(member.EntityId) is not ICharacter { Address: not 0, IsDead: true })
                return true;
        }
        return false;
    }

    private static unsafe bool IsParty(ICharacter character, UIState* ui)
    {
        if ((character.StatusFlags & (StatusFlags.PartyMember | StatusFlags.AllianceMember)) != 0)
            return true;
        if (ui == null || !ui->Buddy.DutyHelperInfo.HasHelpers || ui->Buddy.DutyHelperInfo.DutyHelpers == null)
            return false;
        var members = ui->Buddy.DutyHelperInfo.DutyHelpers;
        for (var index = 0; index < ui->Buddy.DutyHelperInfo.ENpcIds.Length; ++index)
            if (members[index].EntityId == character.EntityId && character.EntityId is not (0 or 0xE0000000))
                return true;
        return false;
    }

    internal unsafe void ObserveDamage(uint caster, ulong target)
    {
        if (!Enabled || disposed || !framework.IsInFrameworkUpdateThread || !IsPvE() ||
            objects.LocalPlayer is not { IsDead: false } player || !player.ClassJob.IsValid || player.ClassJob.Value.Role != 1 ||
            objects.SearchById(target) is not IBattleChara enemy || (enemy.StatusFlags & StatusFlags.Hostile) == 0)
            return;

        if (caster == player.EntityId)
        {
            partyPressure.Remove(target);
            return;
        }
        if (objects.SearchByEntityId(caster) is not ICharacter member || !IsParty(member, UIState.Instance()))
            return;

        var now = Environment.TickCount64;
        if (partyPressure.Count >= 64)
            partyPressure.Clear();
        var previous = partyPressure.TryGetValue(target, out var pressure) && now - pressure.LastHit <= PressureWindow
            ? pressure.PartyHits : 0;
        partyPressure[target] = (now, Math.Min(previous + 1, 16));
    }

    private void ReportDecision(uint actionId, IBattleChara? current, IBattleChara? selected, WrathSelection binding,
        IGameObject player, bool moving, int eligible, uint ranged, WrathTankTargetRank rank)
    {
        var now = Environment.TickCount64;
        if (now < nextDecision || (ranged == 0 && current?.GameObjectId == selected?.GameObjectId))
            return;
        nextDecision = now + 5_000;
        log.Information("[坦克移动选敌] 技能={Action} 移动={Moving} 可选={Eligible} 原距离={Previous} 选择距离={Selected} 远程替补={Ranged} 优先级={Priority} 队友近期命中={Pressure} 交回原选敌={Fallback}。",
            actionId, moving, eligible, FormatDistance(current), FormatDistance(selected), ranged, rank.Priority, rank.Pressure, selected == null);

        string FormatDistance(IBattleChara? target) => target == null
            ? "无"
            : binding.Distance(target, player).ToString("0.00", CultureInfo.InvariantCulture);
    }

    private sealed class WrathSelection
    {
        internal Assembly Assembly { get; }
        private WrathAllianceHealing? alliance;
        internal WrathAllianceHealing Alliance => alliance ??= new(Assembly);
        internal Func<IEnumerable<IBattleChara>> Candidates { get; }
        internal Func<IGameObject, IGameObject, float> Distance { get; } = static (target, player) =>
        {
            var from = player.Position;
            var to = target.Position;
            var horizontal = Vector2.Distance(new(to.X, to.Z), new(from.X, from.Z));
            return Math.Max(0f, horizontal - target.HitboxRadius - player.HitboxRadius);
        };
        internal Func<uint, IGameObject?, bool, int> AreaCount { get; }
        internal Func<uint, IGameObject?, bool, IEnumerable<IGameObject>>? AreaTargets { get; }
        internal Func<uint, bool, bool, bool> ActionReady { get; }
        internal Func<IBattleChara, bool> Invincible { get; }
        internal Func<IGameObject?, bool> HasLineOfSight { get; }
        private readonly FieldInfo? config;
        private readonly PropertyInfo? dpsMode;
        private Func<Enum?>? readPublicMode;

        internal WrathSelection(Assembly assembly)
        {
            Assembly = assembly;
            var dps = assembly.GetType("WrathCombo.AutoRotation.AutoRotationController+DPSTargeting", throwOnError: true)!;
            var functions = assembly.GetType("WrathCombo.CustomComboNS.Functions.CustomComboFunctions", throwOnError: true)!;
            Candidates = dps.GetProperty("BaseSelection")!.GetMethod!.CreateDelegate<Func<IEnumerable<IBattleChara>>>();
            AreaCount = functions.GetMethod("NumberOfEnemiesInRange", [typeof(uint), typeof(IGameObject), typeof(bool)])!
                .CreateDelegate<Func<uint, IGameObject?, bool, int>>();
            ActionReady = functions.GetMethod("ActionReady", [typeof(uint), typeof(bool), typeof(bool)])!
                .CreateDelegate<Func<uint, bool, bool, bool>>();
            var statuses = assembly.GetType("WrathCombo.Extensions.StatusExtensions", throwOnError: true)!;
            Invincible = statuses.GetMethod("get_IsInvincible", [typeof(IBattleChara)])!.CreateDelegate<Func<IBattleChara, bool>>();
            HasLineOfSight = functions.GetMethod("IsInLineOfSight", BindingFlags.Static | BindingFlags.NonPublic, [typeof(IGameObject)])!
                .CreateDelegate<Func<IGameObject?, bool>>();
            var known = assembly.ManifestModule.ModuleVersionId == SupportedTankTargetModule;
            if (known && functions.GetMethod("EnemiesInRange", [typeof(uint), typeof(IGameObject), typeof(bool)]) is { } area &&
                area.ReturnType == typeof(IEnumerable<IGameObject>))
                AreaTargets = area.CreateDelegate<Func<uint, IGameObject?, bool, IEnumerable<IGameObject>>>();
            if (assembly.GetName().Name != "WrathCombo" || (!known && !PluginCompatibility.MatchesMethods(assembly,
                Candidates.Method, AreaCount.Method, ActionReady.Method, Invincible.Method, HasLineOfSight.Method)))
                throw new InvalidOperationException("WrathCombo 的选敌或可攻击状态检查已变化。");
            config = dps.DeclaringType!.GetField("cfg", BindingFlags.Public | BindingFlags.Static);
            var fallback = config?.FieldType.GetProperty("DPSRotationMode");
            if (fallback?.GetMethod is { } getter && (known || PluginCompatibility.MatchesMethods(assembly, getter)))
                dpsMode = fallback;
        }

        internal void BindModeReader(IDalamudPluginInterface pi)
        {
            try { readPublicMode = WrathApiContract.ForProvider(Assembly)?.CreateModeReader(pi); }
            catch (Exception) { readPublicMode = null; }
        }

        internal Enum? ReadDpsMode() => readPublicMode?.Invoke() ??
            (dpsMode != null && config?.GetValue(null) is { } cfg ? dpsMode.GetValue(cfg) as Enum : null);
    }

    private void Unbind()
    {
        Interlocked.CompareExchange(ref active, null, this);
        provider = null;
        ReleaseRaiseSwiftcast();
        ReleaseTankInvulnerabilityProtection();
        ReleaseTargeting();
    }

    private void ReleaseTargeting()
    {
        ReleaseAllianceRaise();
        areaSample = default;
        ResetTwoEnemySelection();
        wrath = null;
        movingUntil = 0;
        partyPressure.Clear();
        wrathPausedForInvincibility = false;
        nextInvincibleCheck = 0;
        RemoveSelectionPatches();
    }

    private void RemoveSelectionPatches()
    {
        foreach (var patch in patches)
        {
            try { patch.Remove(); }
            catch (Exception error) { Warn(error); }
        }
        patches = [];
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "[坦克移动选敌] WrathCombo 选敌协调失败。");
    }

    public void Dispose()
    {
        disposed = true;
        ClearFloor();
        framework.Update -= Update;
        Unbind();
        Emergency.Reset();
        TankHealing.Dispose();
        Raises.Dispose();
    }
}

internal readonly record struct WrathTankTargetRank(float Distance, int Priority, int Pressure)
{
    internal bool HigherPriorityThan(WrathTankTargetRank other) =>
        Priority != other.Priority ? Priority > other.Priority : Pressure > other.Pressure;

    internal bool Precedes(WrathTankTargetRank other) => HigherPriorityThan(other) ||
        (Priority == other.Priority && Pressure == other.Pressure && Distance < other.Distance);
}
