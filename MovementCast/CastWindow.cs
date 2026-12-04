using System.Numerics;

namespace LocalToolkit.MovementCast;

internal sealed class CastWindow
{
    internal const int SettleMs = 350;
    internal const int MaxSampleAgeMs = 250;
    private const float MovementThreshold = 0.015f; // yalms; accumulate small steps from the last anchor
    private Vector2? anchor;
    private long lastMotion = long.MinValue;
    private long sampled = long.MinValue;
    private long lastRestricted = long.MinValue;
    private float budget = float.PositiveInfinity;

    internal void Clear()
    {
        anchor = null;
        lastMotion = sampled = lastRestricted = long.MinValue;
        budget = float.PositiveInfinity;
    }

    internal void Update(long now, Vector2 position, bool bossAvailable, float dodgeSeconds)
    {
        if (sampled != long.MinValue && now - sampled > MaxSampleAgeMs)
            Clear();
        if (anchor is { } prev && Vector2.DistanceSquared(prev, position) > MovementThreshold * MovementThreshold)
        {
            lastMotion = now;
            anchor = position;
        }
        anchor ??= position;
        sampled = now;
        if (!bossAvailable)
        {
            budget = float.PositiveInfinity;
            lastRestricted = long.MinValue;
            return;
        }
        // A single safe pathfinding frame must not restart a long cast during a dodge.
        var observed = float.IsFinite(dodgeSeconds) ? Math.Max(0, dodgeSeconds) : float.PositiveInfinity;
        if (lastRestricted == long.MinValue || observed <= budget || now - lastRestricted >= SettleMs)
        {
            budget = observed;
            lastRestricted = now;
        }
    }

    private bool IsFresh(long now) => sampled != long.MinValue && now >= sampled && now - sampled <= MaxSampleAgeMs;
    private bool Moving(long now) => lastMotion != long.MinValue && now - lastMotion < SettleMs;
    internal bool HasRestriction(long now) => IsFresh(now) && (Moving(now) || float.IsFinite(budget));
    internal string? BlockReason(long now, int milliseconds)
    {
        if (milliseconds <= 0 || !IsFresh(now)) return null;
        if (Moving(now)) return "角色移动或尚未站稳";
        return milliseconds / 1000f > budget ? "Boss Mod 读条窗口不足" : null;
    }
}
