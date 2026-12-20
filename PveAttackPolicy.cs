using System.Numerics;

namespace LocalToolkit;

// The client has one ordinary attack switch, tied to the hard target. Keep ownership
// separate from the player's combat lock, including when they click the same enemy.
internal sealed class PveAttackPolicy
{
    internal ulong Temporary { get; private set; }
    internal ulong Started { get; private set; }
    private ulong rotation;
    private long rotationAt, resumeAt, nextStart, switchAt;

    internal static bool PhysicalRanged(uint job) => job is 5 or 23 or 31 or 38;
    internal static float Range(uint job) => PhysicalRanged(job) ? 25f : 3f;

    internal static float Distance(Vector3 self, float selfRadius, Vector3 enemy, float enemyRadius)
    {
        if (!float.IsFinite(selfRadius) || !float.IsFinite(enemyRadius) || selfRadius < 0 || enemyRadius < 0)
            return float.PositiveInfinity;
        var delta = self - enemy;
        var horizontal = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z) - selfRadius - enemyRadius;
        return MathF.Max(horizontal, MathF.Abs(delta.Y));
    }

    internal void NoteRotation(ulong id, long now)
    {
        if (id is 0 or 0xE0000000 or ulong.MaxValue) return;
        rotation = id;
        rotationAt = now;
    }

    internal ulong Rotation(long now) => now - rotationAt is >= 0 and <= 3500 ? rotation : 0;
    internal bool Waiting(long now) => now < resumeAt;

    internal void Manual(ulong id, long now)
    {
        Temporary = Started = rotation = 0;
        resumeAt = id == 0 ? now + 2000 : 0;
        nextStart = switchAt = 0;
    }

    internal void Observe(ulong current, long now)
    {
        if (Temporary != 0 && Temporary != current)
            Manual(current, now);
        else if (Started != current)
            Started = 0;
    }

    internal void Claim(ulong id, long now)
    {
        Temporary = id;
        switchAt = now + 450;
        nextStart = 0;
    }

    internal void Release()
    {
        Temporary = Started = 0;
        switchAt = nextStart = 0;
    }

    internal void Reset()
    {
        Release();
        rotation = 0;
        resumeAt = 0;
    }

    // Pass only in-range, engaged and visible enemies. A manually selected object
    // is a veto on all other candidates, even if it is friendly, missing or too far.
    internal ulong Choose(ulong current, ulong locked, ulong preferred, ulong hit, ulong nearest,
        bool currentValid, long now)
    {
        if (Waiting(now) || locked != 0 && current != locked) return 0;
        if (current != 0 && (current != Temporary || locked != 0))
            return currentValid ? current : 0;
        if (currentValid && now < switchAt) return current;
        if (preferred != 0) return preferred;
        if (hit != 0) return hit;
        return currentValid ? current : nearest;
    }

    internal bool TryStart(ulong id, bool active, long now)
    {
        if (id == 0 || active || now < nextStart || Waiting(now)) return false;
        nextStart = now + 1200;
        return true;
    }

    internal void Accepted(ulong id) => Started = id;
}
