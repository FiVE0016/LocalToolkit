using System.Numerics;

namespace LocalToolkit;

internal static class PvpWarriorPolicy
{
    internal const uint Job = 21, HeavySwing = 29074, InnerChaos = 29077, FellCleave = 29078,
        Onslaught = 29079, Orogeny = 29080, Blota = 29081, Bloodwhetting = 29082,
        Scream = 29083, Rend = 29084, Cyclone = 29736, Ruination = 41432, Wrath = 41433;
    internal const uint Release = 1303;
    internal const uint Rampage = 43243, Rampart = 43244, FullSwing = 43245;

    internal static bool Weaponskill(uint id) => id is >= HeavySwing and <= FellCleave or Cyclone or Ruination;

    internal static bool ExplicitTarget(ulong visible, ulong target) =>
        target is not (0 or 0xE0000000) && target != visible;

    // An existing queue already blocks rotation in MayRotate. Repeated failed
    // presses must not add another pause after the queue drains.
    internal static bool DeferInput(uint button, bool soft, ulong visible, ulong target, ulong self) =>
        !soft && (!ExplicitTarget(visible, target) || target == self) &&
        (Known(button) || button is PvpTargetPolicy.SingleTarget or Rampage or FullSwing or
            PvpAbilityPolicy.Recuperate or PvpAbilityPolicy.Sprint);

    internal static long AfterInput(long previous, long now, uint action, bool accepted, bool sent) =>
        !accepted ? previous : Math.Max(previous, now + (sent && (Weaponskill(action) ||
            action is Rend or Onslaught or Orogeny or Blota or Wrath or Rampage or FullSwing) ? 200 : 500));

    internal static bool ExpiringChaos(float seconds) => float.IsFinite(seconds) && seconds is > 0 and <= .2f;

    internal static bool CanScream(int units, int maximum, uint button, ReadOnlySpan<uint> self) =>
        maximum > 0 && units == maximum && button == Scream && !self.Contains(Release) &&
        !self.Contains(4286u) && !PvpAbilityPolicy.Incapacitated(self);

    internal static bool UseScream(float edge, bool guard, int targets, uint hp, uint maxHp, int offset = 0) =>
        edge >= 0 && edge <= PvpRadarRange.Search(12, offset) && hp > 0 && hp <= maxHp && targets >= 1 &&
        (edge <= 5 || guard || targets >= 2 || PvpAbilityPolicy.Low(hp, maxHp, 50));

    internal readonly record struct Contact(ulong Id, Vector2 Offset, bool Guard);

    // Evaluate the other enemies along each possible aim. A target already
    // unable to Guard must not inflate the value of refreshing the restriction.
    internal static int Coverage(ulong primary, Vector2 aim, ReadOnlySpan<uint> target, ReadOnlySpan<Contact> others)
    {
        var score = target.Contains(3021u) || target.Contains(Release) ? 0 :
            target.Contains(3054u) || target.Contains(3673u) ? 2 : 1;
        foreach (var contact in others)
            if (contact.Id != primary && InSector(aim, contact.Offset))
                score += contact.Guard ? 2 : 1;
        return score;
    }

    // Only estimate additional targets within a conservative forward sector.
    // The actual area and the effects on individual enemies are server-side.
    internal static bool InSector(Vector2 aim, Vector2 offset)
    {
        var product = aim.LengthSquared() * offset.LengthSquared();
        var dot = Vector2.Dot(aim, offset);
        return float.IsFinite(product) && product > .0001f && dot > 0 && dot * dot >= .5f * product;
    }

    // Avoid knocking a surviving focus target out of the team's attacks.
    internal static bool Swing(bool guard, int allies, double effectiveHp) =>
        double.IsFinite(effectiveHp) && effectiveHp > 0 && (effectiveHp <= 8000 || guard && allies == 0);

    internal readonly record struct Options(bool Chaos, bool Ruination, bool Cyclone, bool Wrath, bool Blota);

    internal static bool Known(uint action) => action is >= HeavySwing and <= Rend
        or Cyclone or Ruination or Wrath or 43244;

    // A ground-distance range check for an enemy-targeted weaponskill includes
    // the attacker's hitbox. A self-centred circle starts at the player's centre.
    internal static bool Covers(float distance, float targetRadius, float radius) =>
        float.IsFinite(distance) && distance >= 0 && float.IsFinite(targetRadius) && targetRadius >= 0 &&
        radius is 6 or 10 && distance <= radius + targetRadius;

    // A transformed button, its matching status and its Wrath sub-option are
    // all required. Never return the gap closers or the untransformed LB.
    internal static bool Ready(uint action, uint adjusted, ReadOnlySpan<uint> statuses, Options options) =>
        action == adjusted && action switch
        {
            InnerChaos => options.Chaos && statuses.Contains(4284u),
            Ruination => options.Ruination && statuses.Contains(4285u),
            Cyclone => options.Cyclone && statuses.Contains(1992u),
            Wrath => options.Wrath && statuses.Contains(4286u),
            _ => false,
        };

    internal static uint BaseButton(uint action) => action switch
    {
        InnerChaos => Blota, Ruination => Rend, Cyclone => Bloodwhetting, Wrath => Scream, _ => 0,
    };

    internal static bool CanPull(float edge, ReadOnlySpan<uint> target, ReadOnlySpan<uint> self, int offset = 0)
    {
        if (!(edge > 5 && edge <= PvpRadarRange.Search(15, offset)) || self.Contains(4284u) || PvpAbilityPolicy.Incapacitated(self) ||
            PvpMitigation.DamageTaken(Blota, target, self) <= 0) return false;
        foreach (var status in target)
            if (status is 1343 or 3054 or 3673 or Release or 1320 or 1355 or 1512 or 1983 or 1984 or
                2663 or 3248 or 4096 or 4235 or 4477 or 4620 or 5176) return false;
        return true;
    }

    // Only the separately enabled Frontline opener may precede combat or a
    // manual Rend. A valid live recommendation is still required for this enemy.
    internal static uint Extended(uint probe, uint recommended, bool inCombat, bool ready, bool frontlinePull = false) =>
        !Known(recommended) || !ready ? 0u : probe switch
        {
            Blota when frontlinePull && recommended is not (Scream or Rampart or InnerChaos) => Blota,
            Blota when inCombat && recommended == Blota => Blota,
            Cyclone or Wrath when inCombat => probe,
            _ => 0,
        };
}
