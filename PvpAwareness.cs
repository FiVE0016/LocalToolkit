using System.Numerics;

namespace LocalToolkit;

// Framework-thread snapshot of currently loaded players. Never retains names or object pointers.
internal sealed class PvpAwareness
{
    internal const int Radius = 100;
    internal const int Nearby = 25;
    internal const int AimRange = 30;
    internal const int ThreatMs = 1200;

    internal readonly record struct Contact(uint Id, uint Job, float X, float Z, int Hp, bool Enemy,
        bool Targeting, bool Attacking, bool Guarding, int Focus, float GuardAgo, float PurifyAgo, float LimitAgo,
        PvpRadarTeam Team, bool LockedOn)
    {
        internal float DistanceSquared => X * X + Z * Z;
    }

    private struct UseTime
    {
        internal long At;
        private ulong sequence;

        // One cast may have an initial reply, a status transition, and a later effect
        // under a different global sequence (e.g. Warrior). Keep its first timestamp.
        internal void Mark(long at, ulong key)
        {
            if (key != 0 && key == sequence || At > 0 && at - At < 6000) return;
            At = at;
            sequence = key;
        }
    }

    private sealed class History(uint job, bool enemy)
    {
        internal readonly uint Job = job;
        internal readonly bool Enemy = enemy;
        internal UseTime Guard, Purify, Limit;
        internal long LastSeen, LastAttack, LastFocus;
        internal uint FocusId;
        internal bool WasGuarding;
        internal int Index = -1;
        internal bool Protected;
    }

    private readonly Dictionary<uint, History> players = new(80);
    private readonly Contact[] buffer = new Contact[128];
    private int count;
    private long now;

    internal ReadOnlySpan<Contact> Contacts => buffer.AsSpan(0, count);
    internal float NearestEnemySquared { get; private set; } = float.PositiveInfinity;
    // Display settings must not change the fixed tactical radius used by retreat and guard.
    internal (int Enemies, int Allies) RadarCounts(int range)
    {
        var enemies = 0;
        var allies = 0;
        foreach (ref readonly var c in Contacts)
        {
            if (c.DistanceSquared > range * range) continue;
            if (c.Enemy) ++enemies;
            else ++allies;
        }
        return (enemies, allies);
    }

    internal bool Active { get; private set; }
    internal int Allies { get; private set; }
    internal int Enemies { get; private set; }
    internal int Targeting { get; private set; }
    internal int Attackers { get; private set; }
    internal bool Danger { get; private set; }
    internal bool ShouldGuard { get; private set; }
    internal bool Retreat { get; private set; }
    internal float Heading { get; private set; }
    internal float SafeAngle { get; private set; } = float.NaN;

    internal void Reset()
    {
        players.Clear();
        Begin(0, 0);
    }

    internal void Begin(long at, float heading)
    {
        if (at < now) players.Clear();
        now = at;
        Heading = heading;
        count = Allies = Enemies = Targeting = Attackers = 0;
        NearestEnemySquared = float.PositiveInfinity;
        Danger = Retreat = ShouldGuard = Active = false;
        SafeAngle = float.NaN;
        foreach (var entry in players.Values) entry.Index = -1;
    }

    // Enemies outside skill range, mounted and untargetable opponents still appear on the radar.
    internal bool Add(uint id, uint job, float x, float z, int hp, bool enemy, bool aimed, bool guarding, bool protectedTarget,
        PvpRadarTeam team = PvpRadarTeam.Unknown)
    {
        var d2 = x * x + z * z;
        if (id is 0 or 0xE0000000 || job == 0 || hp is <= 0 or > 100 ||
            !(d2 <= Radius * Radius) || count == buffer.Length) return false;
        if (!players.TryGetValue(id, out var h) || h.Job != job || h.Enemy != enemy)
            players[id] = h = new(job, enemy);
        if (h.Index >= 0) return false;
        h.Index = count;
        h.Protected = protectedTarget;
        if (enemy) NearestEnemySquared = MathF.Min(NearestEnemySquared, d2);
        var aiming = enemy && aimed && d2 <= AimRange * AimRange;
        if (aiming) ++Targeting;
        if (d2 <= Nearby * Nearby)
        {
            if (enemy) ++Enemies;
            else ++Allies;
        }
        buffer[count++] = new(id, job, x, z, hp, enemy, aiming, false, guarding, 0, -1, -1, -1, team, enemy && aimed);
        return true;
    }

    private History? Known(uint id) =>
        players.TryGetValue(id, out var h) && h.Index >= 0 ? h : null;

    // GlobalSequence identifies an effect, not a player's request. Only fall back
    // to it on receipt of a targeted effect of a known skill. Keep namespaces distinct.
    internal static ulong ObservationKey(uint action, ushort sourceSequence, uint globalSequence, bool hasTargets)
    {
        if (action is not (PvpAbilityPolicy.Guard or PvpAbilityPolicy.Purify) && !PvpAllLimits.IsLimit(action)) return 0;
        if (sourceSequence != 0) return sourceSequence;
        return hasTargets && globalSequence != 0 ? (1UL << 32) | globalSequence : 0;
    }

    internal void Used(long at, uint source, uint action, ulong sequence)
    {
        if (sequence == 0 || now < at || now - at > 2000 || Known(source) is not { Enemy: true } h) return;
        if (action == PvpAbilityPolicy.Guard) h.Guard.Mark(at, sequence);
        else if (action == PvpAbilityPolicy.Purify) h.Purify.Mark(at, sequence);
        else if (PvpAllLimits.IsLimit(action)) h.Limit.Mark(at, sequence);
    }

    // Allied single-target votes and incoming damage (including area hits) use separate evidence.
    internal void Hit(long at, uint source, uint target, uint self, bool singleTarget)
    {
        if (source == self || at > now || now - at > PvpFocusTracker.WindowMs || Known(source) is not { } h) return;
        if (h.Enemy)
        {
            if (target == self) h.LastAttack = Math.Max(at, h.LastAttack);
        }
        else if (singleTarget && at >= h.LastFocus && Known(target) is { Enemy: true })
        {
            h.LastFocus = at;
            h.FocusId = target;
        }
    }

    private bool Recent(long at, int window) => at > 0 && at <= now && now - at <= window;
    private float Ago(long at, int seconds) => Recent(at, seconds * 1000) ? (now - at) / 1000f : -1f;

    internal void Complete(int hp)
    {
        if (hp is <= 0 or > 100) { Reset(); return; }
        var away = Vector2.Zero;
        foreach (var (key, h) in players)
        {
            // Discard memory immediately on death, disappearance, or leaving observation range.
            if (h.Index < 0) { players.Remove(key); continue; }
            ref var c = ref buffer[h.Index];
            var attacking = h.Enemy && Recent(h.LastAttack, ThreatMs);
            if (attacking) ++Attackers;
            if (h.Enemy)
            {
                // Seeing Guard already up on first contact cannot establish when it began.
                if (c.Guarding && !h.WasGuarding && Recent(h.LastSeen, 350)) h.Guard.Mark(now, 0);
                h.WasGuarding = c.Guarding;
                h.LastSeen = now;
                c = c with { Attacking = attacking, GuardAgo = Ago(h.Guard.At, 30), PurifyAgo = Ago(h.Purify.At, 30),
                    LimitAgo = Ago(h.Limit.At, 90) };
            }
            else if (Recent(h.LastFocus, PvpFocusTracker.WindowMs) && Known(h.FocusId) is { Enemy: true } target)
            {
                ref var focused = ref buffer[target.Index];
                focused = focused with { Focus = focused.Focus + 1 };
            }
            else h.FocusId = 0;

            var offset = new Vector2(c.X, c.Z);
            var d = offset.Length();
            if (d is > .1f and < 40f)
            {
                var strength = c.Enemy ? attacking || c.Targeting ? -2f : -1f : .45f;
                away += offset * (strength * (1 - d / 40f) / d);
            }
        }

        // A hard target alone is weak evidence. Reserve Guard unless health is already
        // falling and multiple opponents are engaged or aiming at low HP.
        var outnumbered = Enemies >= Allies + 3;
        ShouldGuard = hp <= 85 && Attackers >= 3 ||
                      hp <= 70 && (Attackers >= 2 || Attackers > 0 && Targeting >= 3) ||
                      hp <= 50 && Targeting >= 3;
        Retreat = hp <= 65 && (outnumbered || Attackers >= 3) ||
                  hp <= 35 && (Enemies != 0 || Attackers != 0);
        Danger = ShouldGuard || Retreat || Targeting >= 3 || Attackers >= 2 ||
                 outnumbered && (hp < 85 || Targeting > 0);
        // This heading reflects visible players only. It is never a navigable path.
        if (Danger && away.LengthSquared() > .01f) SafeAngle = MathF.Atan2(away.X, away.Y);
        Active = true;
    }

    internal int Focus(uint id) => Active && Known(id) is { Enemy: true } h ? buffer[h.Index].Focus : 0;

    internal bool Exposed(uint id)
    {
        if (!Active || Known(id) is not { Enemy: true, Protected: false } h) return false;
        var c = buffer[h.Index];
        return !c.Guarding && (c.GuardAgo is >= 1 and <= 10 || c.PurifyAgo is >= 1 and <= 8);
    }
}
