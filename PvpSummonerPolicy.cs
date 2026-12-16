using System.Numerics;

namespace LocalToolkit;

internal static class PvpSummonerPolicy
{
    internal const uint Job = 27, Ruin = 29664, Astral = 29665, Fountain = 29666,
        Cyclone = 29667, Strike = 29668, Slipstream = 29669, Mountain = 29671,
        RuinIV = 41482, Necrotize = 41483, Deathflare = 41484, Purgatory = 41485, FurtherRuin = 4399,
        Bahamut = 29673, Phoenix = 29678, Comet = 43252;

    internal static bool Basic(uint id) => id is Ruin or Astral or Fountain or RuinIV;
    internal static bool SkipDash(uint job, uint id, bool automatic) =>
        automatic && job == Job && id == Cyclone;

    internal static bool Recommendation(uint id) => Basic(id) || id is Cyclone or Strike or Slipstream or
        Mountain or Necrotize or Deathflare or Purgatory or 29670 or 43291;

    internal static bool HasCast(uint action) => action is Ruin or Astral or Slipstream;

    internal static bool HoldCast(uint action, long stillMs, int castMs) =>
        HasCast(action) && stillMs < 250 && castMs > 0;

    internal static bool LimitReady(int units, int capacity, ReadOnlySpan<uint> self) =>
        capacity > 0 && units == capacity && !self.Contains(3228u) && !self.Contains(3229u);

    internal static bool NeedsPhoenix(uint hp, uint max, ReadOnlySpan<uint> statuses) =>
        PvpAbilityPolicy.Low(hp, max, 50) && !statuses.Contains(3230u);

    internal static bool CanComet(uint zoneUse, uint equipped, float gcd, uint hp, uint max, bool safe) =>
        zoneUse is 18 or 39 && equipped == Comet && gcd == 0 && safe &&
        max > 0 && hp <= max && hp * 100UL >= max * 80UL;

    internal static int Required(uint action, bool large) => action switch
    {
        Phoenix => 2,
        Bahamut => large ? 3 : 2,
        Comet when large => 3,
        _ => int.MaxValue,
    };

    internal readonly record struct GroundPlan(uint Action, Vector3 Point, int Count, float Spread);

    internal static int Covered(uint action, Vector3 center, ReadOnlySpan<Vector3> players, out float spread)
    {
        spread = 0;
        var count = 0;
        var radius = action == Comet ? 10 : 15;
        foreach (var position in players)
        {
            var distance = Vector3.DistanceSquared(position, center);
            if (!(distance <= radius * radius) || Math.Abs(position.Y - center.Y) > 4) continue;
            spread += distance;
            count++;
        }
        return count;
    }

    // Try occupied ground and the mean of each local cluster. This bounds
    // Frontline work to two scores per player, without a cubic pair search.
    internal static GroundPlan PickGround(Vector3 origin, ReadOnlySpan<Vector3> enemies,
        ReadOnlySpan<Vector3> injured, bool large, bool limit, bool comet, ReadOnlySpan<Vector3> priority = default)
    {
        if (enemies.IsEmpty || !float.IsFinite(origin.LengthSquared())) return default;
        if (limit)
        {
            var rescue = Find(Phoenix, origin, injured, large);
            if (rescue.Action != 0) return rescue;
            var attack = Find(Bahamut, origin, enemies, large, priority);
            if (attack.Action != 0) return attack;
        }
        return comet ? Find(Comet, origin, enemies, large) : default;
    }

    private static GroundPlan Find(uint action, Vector3 origin, ReadOnlySpan<Vector3> players, bool large, ReadOnlySpan<Vector3> priority = default)
    {
        var minimum = Required(action, large);
        if (players.Length < minimum) return default;
        var diameter = action == Comet ? 20 : 30;
        GroundPlan best = default;
        var bestUrgent = 0;
        foreach (var p in players)
        {
            var sum = Vector3.Zero;
            var n = 0;
            foreach (var other in players)
                if (Vector3.DistanceSquared(p, other) <= diameter * diameter && Math.Abs(p.Y - other.Y) <= 4)
                {
                    sum += other;
                    ++n;
                }
            if (n < minimum) continue;
            for (var i = 0; i < 2; i++)
            {
                var point = i == 0 ? p : sum / n;
                var range = Vector3.Distance(origin, point);
                if (!float.IsFinite(range)) continue;
                if (range > 29.8f) point = origin + (point - origin) * (29.8f / range);
                var count = Covered(action, point, players, out var spread);
                if (count < minimum || count < best.Count) continue;
                var urgent = priority.IsEmpty ? 0 : Covered(action, point, priority, out _);
                if (count == best.Count && (urgent < bestUrgent || urgent == bestUrgent && spread >= best.Spread)) continue;
                bestUrgent = urgent;
                best = new(action, point, count, spread);
            }
        }
        return best;
    }

    internal static uint Next(uint basic, bool mountain, bool slipstream) =>
        !Basic(basic) ? 0 : basic == RuinIV ? RuinIV :
        mountain ? Mountain : slipstream ? Slipstream : basic;

    internal static bool Protected(ReadOnlySpan<uint> statuses) =>
        statuses.Contains(3054u) || statuses.Contains(3673u) || statuses.Contains(4096u) ||
        statuses.Contains(3039u) || statuses.Contains(1302u);

    internal static int Radius(uint action) => action switch
    {
        Slipstream => 10,
        RuinIV or Deathflare or Purgatory => 5,
        _ => 0,
    };

    // A hand-picked target and party focus still precede splash coverage.
    internal static int Coverage(uint action, double hp, Vector3 center, ReadOnlySpan<Vector3> contacts)
    {
        var radius = Radius(action);
        if (radius == 0 || contacts.IsEmpty || !double.IsFinite(hp)) return 0;
        var potency = action switch { Slipstream => 9000, RuinIV => 8000, Deathflare => 10000, _ => 7500 };
        if (hp <= potency) return contacts.Length + 1;
        var count = 0;
        foreach (var position in contacts)
            if (Vector3.DistanceSquared(position, center) <= radius * radius) ++count;
        return count;
    }
}
