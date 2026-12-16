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
            if (!RotationEnabled || disposed || completed || !client.IsLoggedIn || !client.IsPvPExcludingDen ||
                client.TerritoryType is 0 or PvpTargetPolicy.Den || !daily.Ready || daily.Maintenance ||
                !(cfg.PvpEnemyWatch || cfg.PvpRadar || cfg.PvpPredictGuard || cfg.PvpRetreat || cfg.PvpSmartBurst ||
                  cfg.PvpSmartFocus || cfg.PvpSmartLimit || cfg.PvpExecute) ||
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
            var sound = cfg.PvpTacticalHud && cfg.PvpRadar && cfg.PvpRadarSound;
            if (!sound) radarAlert.Reset();
            if (now < nextTacticalScan) return;
            nextTacticalScan = now + 100;
            tacticalZone = client.TerritoryType;
            tacticalSelf = player.EntityId;
            Awareness.Begin(now, player.Rotation);
            var origin = player.Position;
            var sheet = data.GetExcelSheet<Skill>();
            var attack = sound ? PvpTargetPolicy.BasicAttack(player.ClassJob.RowId) : 0;
            Skill? basic = attack != 0 && ActionManager.MemberFunctionPointers.CanUseActionOnTarget != null &&
                ActionManager.MemberFunctionPointers.GetActionInRangeOrLoS != null &&
                sheet.GetRowOrDefault(attack) is { IsPvP: true, CanTargetHostile: true, Range: > 0 } basicRow &&
                basicRow.ClassJob.RowId == player.ClassJob.RowId ? basicRow : null;
            var radarRange = basic is { } opener ? cfg.RadarRangeFor(player.ClassJob.RowId, opener.Range) : 0;
            Span<uint> inRange = stackalloc uint[128];
            var inRangeCount = 0;
            Span<uint> statusBuffer = stackalloc uint[64];
            foreach (var obj in objects.CharacterManagerObjects)
            {
                if (obj is not IPlayerCharacter { IsDead: false, CurrentHp: > 0, MaxHp: > 0,
                        EntityId: not (0 or 0xE0000000), Address: not 0 } other || other.EntityId == tacticalSelf) continue;
                var delta = other.Position - origin;
                if (!(delta.X * delta.X + delta.Z * delta.Z <= PvpAwareness.Radius * PvpAwareness.Radius)) continue;
                var enemy = ActionManager.ClassifyTarget((Character*)other.Address) == ActionManager.TargetCategory.Enemy;
                if (enemy && basic is { } skill && inRangeCount < inRange.Length && InRadarReach(player, other, skill, radarRange))
                    inRange[inRangeCount++] = other.EntityId;
                var effects = statusBuffer[..(enemy ? CopyStatuses(other, statusBuffer) : 0)];
                var guarding = effects.Contains(3054u) || effects.Contains(3673u);
                var protectedTarget = PvpMitigation.IsInvulnerable(effects) || effects.Contains(3119u) ||
                    effects.Contains(3248u) || !other.IsTargetable;
                Awareness.Add(other.EntityId, other.ClassJob.RowId, delta.X, delta.Z, Health(other), enemy,
                    other.TargetObjectId == player.GameObjectId, guarding, protectedTarget);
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
            if (radarAlert.Observe(now, basic?.RowId ?? 0, inRange[..inRangeCount])) TryRadarSound();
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
