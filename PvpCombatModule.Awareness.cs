using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Skill = Lumina.Excel.Sheets.Action;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private readonly record struct TacticalEffect(long At, uint Source, uint Target, uint Action, ulong Sequence);
    private const int TacticalCapacity = 192;
    private readonly Queue<TacticalEffect> tacticalQueue = new(TacticalCapacity);
    private volatile uint tacticalSelf;
    private int tacticalGeneration;
    private uint tacticalZone;
    private long nextTacticalScan, nextTacticalWarning;
    internal PvpAwareness Awareness { get; } = new();

    // This receiver can run on a network thread. Never store native pointers, resolve
    // objects or inspect the game sheets here. Drop excess events instead of blocking a frame.
    private void QueueTacticalEffect(uint source, ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        try
        {
            var generation = Volatile.Read(ref tacticalGeneration);
            var self = tacticalSelf;
            if (self == 0 || source is 0 or 0xE0000000 || source == self || header == null || header->ActionType != 1)
                return;
            var action = header->ActionId;
            var sequence = PvpAwareness.ObservationKey(action, header->SourceSequence, header->GlobalSequence,
                header->NumTargets > 0 && targets != null && effects != null);
            uint damaged = 0;
            if (effects != null && targets != null)
            {
                var count = Math.Min((int)header->NumTargets, 32);
                for (var i = 0; i < count && damaged == 0; ++i)
                {
                    var id = targets[i].ObjectId;
                    if (id is 0 or 0xE0000000 || id == source || id != self && count != 1) continue;
                    foreach (var effect in effects[i].Effects)
                    {
                        if (effect.Type is not (3 or 5 or 6) || (effect.Param4 & 0x80) != 0 ||
                            effect.Value == 0 && ((effect.Param4 & 0x40) == 0 || effect.Param3 == 0)) continue;
                        damaged = id;
                        break;
                    }
                }
            }
            if (sequence == 0 && damaged == 0) return;
            lock (tacticalQueue)
            {
                if (generation != tacticalGeneration || self != tacticalSelf) return;
                if (tacticalQueue.Count >= TacticalCapacity) tacticalQueue.Dequeue();
                tacticalQueue.Enqueue(new(Environment.TickCount64, source, damaged, action, sequence));
            }
        }
        catch (Exception) { /* Optional observations cannot affect action processing. */ }
    }

    private void ResetAwareness()
    {
        tacticalSelf = tacticalZone = 0;
        nextTacticalScan = 0;
        lock (tacticalQueue)
        {
            Interlocked.Increment(ref tacticalGeneration);
            tacticalQueue.Clear();
        }
        radarAlert.Reset();
        Awareness.Reset();
    }

    private void RefreshAwareness(long now)
    {
        try
        {
            var cfg = Preferences.Current;
            if (!RotationEnabled || disposed || completed || !client.IsLoggedIn || !InPvpFight ||
                !daily.Ready || daily.Maintenance ||
                !(cfg.PvpEnemyWatch || cfg.PvpRadar || cfg.PvpPredictGuard || cfg.PvpRetreat || cfg.PvpSmartBurst ||
                  cfg.PvpSmartFocus || cfg.PvpSmartLimit || cfg.PvpExecute || cfg.PvpAvoidGuarded ||
                  cfg.PvpBurstAfterGuard || cfg.PvpManualGuard) ||
                condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
                condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78] ||
                condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                ActionManager.MemberFunctionPointers.ClassifyTarget == null ||
                objects.LocalPlayer is not IPlayerCharacter { IsDead: false, CurrentHp: > 0, MaxHp: > 0,
                    EntityId: not (0 or 0xE0000000), Address: not 0 } player)
            {
                if (tacticalSelf != 0 || Awareness.Active) ResetAwareness();
                return;
            }
            if (tacticalSelf != 0 && (tacticalSelf != player.EntityId || tacticalZone != client.TerritoryType))
                ResetAwareness();
            var enabledCues = cfg.RadarCues;
            var sound = enabledCues != RadarCue.None;
            if (!sound) radarAlert.Reset();
            if (now < nextTacticalScan) return;
            nextTacticalScan = now + 100;
            tacticalZone = client.TerritoryType;
            tacticalSelf = player.EntityId;
            Awareness.Begin(now, player.Rotation);
            var origin = player.Position;
            var frontline = cfg.PvpRadar && cfg.PvpTacticalHud &&
                data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(tacticalZone)
                    is { IsPvpZone: true, TerritoryIntendedUse.RowId: 18 };
            var sheet = data.GetExcelSheet<Skill>();
            var job = player.ClassJob.RowId;
            var attack = sound && cfg.PvpRadarSoundVisibleOnly ? PvpTargetPolicy.BasicAttack(job) : 0;
            Skill? basic = attack != 0 && ActionManager.MemberFunctionPointers.CanUseActionOnTarget != null &&
                ActionManager.MemberFunctionPointers.GetActionInRangeOrLoS != null &&
                sheet.GetRowOrDefault(attack) is { IsPvP: true, CanTargetHostile: true, Range: > 0 } basicRow &&
                basicRow.ClassJob.RowId == player.ClassJob.RowId ? basicRow : null;
            var radarRange = sound ? cfg.RadarRangeFor(job, RadarBasicRange(job)) : 0;
            Span<uint> inRange = stackalloc uint[128];
            var inRangeCount = 0;
            Span<uint> statusBuffer = stackalloc uint[64];
            foreach (var obj in objects.CharacterManagerObjects)
            {
                if (obj is not IPlayerCharacter { IsDead: false, CurrentHp: > 0, MaxHp: > 0,
                        EntityId: not (0 or 0xE0000000), Address: not 0 } other || other.EntityId == tacticalSelf ||
                    !IsDuelOpponent(other.EntityId)) continue;
                var delta = other.Position - origin;
                var distanceSquared = delta.X * delta.X + delta.Z * delta.Z;
                if (!(distanceSquared <= PvpAwareness.Radius * PvpAwareness.Radius)) continue;
                var character = (Character*)other.Address;
                var enemy = InDuel || ActionManager.ClassifyTarget(character) == ActionManager.TargetCategory.Enemy;
                var effects = statusBuffer[..(enemy ? CopyStatuses(other, statusBuffer) : 0)];
                var guarding = effects.Contains(3054u) || effects.Contains(3673u);
                if (enemy && statsOwner != 0) guardWatch.Observe(other.EntityId, other.ClassJob.RowId, now, guarding);
                var protectedTarget = PvpMitigation.IsInvulnerable(effects) || effects.Contains(3119u) ||
                    effects.Contains(3248u) || !other.IsTargetable;
                var added = Awareness.Add(other.EntityId, other.ClassJob.RowId, delta.X, delta.Z, Health(other), enemy,
                    other.TargetObjectId == player.GameObjectId, guarding, protectedTarget,
                    PvpRadarColors.TeamFor(frontline, character->Battalion));
                if (added && sound && enemy && distanceSquared <= radarRange * radarRange && inRangeCount < inRange.Length &&
                    (!cfg.PvpRadarSoundVisibleOnly || basic is { } skill && InRadarReach(player, other, skill, radarRange)))
                    inRange[inRangeCount++] = other.EntityId;
            }
            Span<TacticalEffect> pending = stackalloc TacticalEffect[TacticalCapacity];
            var count = 0;
            lock (tacticalQueue)
                while (tacticalQueue.TryDequeue(out var e)) pending[count++] = e;
            var at = Environment.TickCount64;
            foreach (var effect in pending[..count])
            {
                if (at - effect.At > PvpFocusTracker.WindowMs) continue;
                var stamp = Math.Min(effect.At, now);
                if (effect.Sequence != 0) Awareness.Used(stamp, effect.Source, effect.Action, effect.Sequence);
                if (effect.Target == 0) continue;
                var single = effect.Target != tacticalSelf && sheet.GetRowOrDefault(effect.Action) is { } row && FocusAction(row);
                Awareness.Hit(stamp, effect.Source, effect.Target, tacticalSelf, single);
            }
            Awareness.Complete(Health(player));
            if (sound)
            {
                var cues = radarAlert.Observe(now, job, inRange[..inRangeCount], enabledCues, cfg.PvpRadarIndependentSounds);
                if ((cues & RadarCue.Stay) != 0) TryRadarSound(cfg.PvpRadarStaySoundId);
                if ((cues & RadarCue.Enter) != 0) TryRadarSound(cfg.PvpRadarSoundId);
                if ((cues & RadarCue.Exit) != 0) TryRadarSound(cfg.PvpRadarExitSoundId);
            }
        }
        catch (Exception ex)
        {
            ResetAwareness();
            nextTacticalScan = now + 2000;
            if (now < nextTacticalWarning) return;
            nextTacticalWarning = now + 15000;
            log.Warning("[PvP] 战场态势暂不可用，继续常规循环。{Error}", DiagnosticPrivacy.Error(ex));
        }
    }
}
