using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Mch = LocalToolkit.PvpMachinistPolicy;
using Tower = LocalToolkit.PvpTurretPolicy;

namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    private Dictionary<ulong, Vector3> turretLatest = new(16), turretPrevious = new(16);
    private long turretSample, turretPreviousAt, nextTurretSearch;
    private uint turretZone;
    private ulong turretOwner;

    private void ResetTurret()
    {
        if (turretOwner == 0) return;
        turretOwner = 0;
        turretZone = 0;
        turretSample = turretPreviousAt = nextTurretSearch = 0;
        turretLatest.Clear();
        turretPrevious.Clear();
    }

    private void SampleTurretMovement(IPlayerCharacter player, long now)
    {
        var zone = client.TerritoryType;
        if (turretOwner != player.GameObjectId || turretZone != zone || now - turretSample > 1500)
            ResetTurret();
        if (turretOwner != 0 && now - turretSample < 450) return;
        turretOwner = player.GameObjectId;
        turretZone = zone;
        turretPreviousAt = turretSample;
        turretSample = now;
        (turretPrevious, turretLatest) = (turretLatest, turretPrevious);
        turretLatest.Clear();
        var origin = player.Position;
        turretLatest[turretOwner] = origin;
        foreach (var actor in objects.CharacterManagerObjects)
        {
            if (actor is not IPlayerCharacter { IsDead: false, IsTargetable: true, CurrentHp: > 0 } pc ||
                pc.GameObjectId == turretOwner || !IsDuelOpponent(pc.EntityId)) continue;
            var position = pc.Position;
            if (Vector3.DistanceSquared(origin, position) <= 36 * 36)
                turretLatest[pc.GameObjectId] = position;
        }
    }

    private bool LeavingDuringCast(IPlayerCharacter player, IBattleChara enemy, float edge, long now)
    {
        if (edge < 24 || turretOwner != player.GameObjectId ||
            !turretPrevious.TryGetValue(turretOwner, out var oldSelf) ||
            !turretPrevious.TryGetValue(enemy.GameObjectId, out var oldEnemy)) return false;
        var delta = oldEnemy - oldSelf;
        var previous = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z) - player.HitboxRadius - enemy.HitboxRadius;
        return Mch.LeavingRange(edge, previous, now - turretPreviousAt);
    }

    // Tactical crystals are untargetable battle NPCs. Do not infer one from
    // the map center, translated name or a party member's position.
    private bool TryCrystalPosition(out Vector3 point)
    {
        point = default;
        if (!Tower.CrystalMap(client.TerritoryType)) return false;
        foreach (var actor in objects.CharacterManagerObjects)
        {
            if (actor is not IBattleNpc { BaseId: Tower.CrystalBase, NameId: Tower.CrystalName,
                    Address: not 0, IsDead: false } crystal) continue;
            point = crystal.Position;
            return float.IsFinite(point.LengthSquared());
        }
        return false;
    }

    private IBattleChara? TurretCandidate(IPlayerCharacter player, ulong visible, long now)
    {
        var origin = player.Position;
        var placement = Math.Min(Tower.Range, RotationRange(Tower.Range));
        var prefer = Preferences.Current.PvpPreferSelected;
        PvpTargetPolicy.Rank best = default;
        IBattleChara? selected = null;
        foreach (var obj in objects.CharacterManagerObjects)
        {
            if (obj is not IPlayerCharacter { IsDead: false, IsTargetable: true, CurrentHp: > 0, Address: not 0 } enemy ||
                enemy.GameObjectId is 0 or 0xE0000000 || enemy.GameObjectId == player.GameObjectId ||
                !IsDuelOpponent(enemy.EntityId) || !Tower.InSample(origin, enemy.Position, placement) ||
                !ActionManager.CanUseActionOnTarget(Mch.Basic, (GameObject*)enemy.Address)) continue;
            var rank = new PvpTargetPolicy.Rank(MachinistHp(player, enemy, Mch.Turret), enemy.GameObjectId == visible,
                Vector3.Distance(origin, enemy.Position), enemy.GameObjectId, focus.Count(now, enemy.EntityId));
            if (!rank.BetterThan(best, prefer) || !InPvpSight(enemy)) continue;
            best = rank;
            selected = enemy;
        }
        return selected;
    }

    private bool TryTurretPoint(IPlayerCharacter player, IBattleChara enemy, long now, bool selected, out Vector3 point)
    {
        point = default;
        if (now < nextTurretSearch || !InPvpSight(enemy) ||
            !double.IsFinite(MachinistHp(player, enemy, Mch.Turret))) return false;
        nextTurretSearch = now + 300;
        SampleTurretMovement(player, now);
        var origin = player.Position;
        var placement = Math.Min(Tower.Range, RotationRange(Tower.Range));
        var zone = client.TerritoryType;
        var primary = enemy.GameObjectId;
        // Bound both the visibility probes and the pairwise search in Frontline.
        Span<Tower.Contact> foes = stackalloc Tower.Contact[16];
        Span<Vector3> allies = stackalloc Vector3[7];
        var count = 0;
        var friends = 0;
        foreach (var actor in objects.CharacterManagerObjects)
        {
            if (actor is not IBattleChara { IsTargetable: true, IsDead: false, Address: not 0, CurrentHp: > 0 } other ||
                other.GameObjectId is 0 or 0xE0000000 || other.GameObjectId == turretOwner ||
                !EligibleEnemy(zone, other))
                continue;
            var pos = other.Position;
            if (!Tower.InSample(origin, pos, placement)) continue;
            if (!ActionManager.CanUseActionOnTarget(Mch.Basic, (GameObject*)other.Address))
            {
                if (friends < allies.Length && other is IPlayerCharacter && Mch.TurretReach(origin, pos))
                    for (var i = 0; i < party.Length; i++)
                        if (party[i]?.EntityId == other.EntityId) { allies[friends++] = pos; break; }
                continue;
            }
            var chosen = other.GameObjectId == primary;
            if (count == foes.Length && !chosen) continue;
            if (!chosen && (!double.IsFinite(MachinistHp(player, other, Mch.Turret)) || !InPvpSight(other)))
                continue;
            var velocity = turretPrevious.TryGetValue(other.GameObjectId, out var previous)
                ? Tower.Velocity(pos, previous, now - turretPreviousAt) : Vector3.Zero;
            if (count == foes.Length) --count;
            foes[count++] = new(pos, velocity, chosen);
        }
        Vector3? objective = TryCrystalPosition(out var crystal) ? crystal : null;
        var requirePrimary = selected || Preferences.Current.PvpBurstAfterGuard;
        if (!Tower.TryPick(origin, foes[..count], allies[..friends], objective, out var aim, requirePrimary, placement) ||
            !TryPvpGround(origin, aim, placement, out point)) return false;
        foreach (var foe in foes[..count])
            if ((!requirePrimary || foe.Primary) &&
                Tower.Covers(point, foe.Position) && GroundLineClear(point, foe.Position))
                return Mch.TurretReach(player.Position, point);
        return false;
    }

    // The crystal floats above the floor. A midpoint can also fall across a
    // wall or a drop even when the original enemy passed its visibility check.
    private static bool TryPvpGround(Vector3 origin, Vector3 aim, float range, out Vector3 point)
    {
        point = default;
        if (BGCollisionModule.MemberFunctionPointers.RaycastMaterialFilter == null ||
            !BGCollisionModule.RaycastMaterialFilter(aim + Vector3.UnitY * 1.5f, -Vector3.UnitY, out var floor, 3.5f)
            || !(Vector3.DistanceSquared(origin, floor.Point) <= range * range)
            || !GroundLineClear(origin, floor.Point)) return false;
        point = floor.Point;
        return true;
    }

    private static bool GroundLineClear(Vector3 origin, Vector3 target)
    {
        if (BGCollisionModule.MemberFunctionPointers.RaycastMaterialFilter == null) return false;
        var ray = target - origin;
        var length = ray.Length();
        return length <= .01f || !BGCollisionModule.RaycastMaterialFilter(origin + Vector3.UnitY * 2,
            ray / length, out _, length);
    }
}
