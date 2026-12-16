using System.Numerics;

namespace LocalToolkit;

// Per-match travel state. A successful UseAction only means that a request was
// accepted locally. Count a ride only on a subsequent transition to mounted.
internal sealed class PvpMountWindow
{
    internal const int EnemyRadius = 100;
    private long pendingUntil, retryAt, dismountedAt;
    internal int EnemyHolds { get; private set; }

    // Horizontal distance between player centres includes opponents above or below a ledge.
    internal static bool InsideRadius(Vector3 origin, Vector3 position)
    {
        var delta = position - origin;
        return delta.X * delta.X + delta.Z * delta.Z <= EnemyRadius * EnemyRadius;
    }

    internal void HoldForEnemy() => ++EnemyHolds;
    private bool wasMounted;
    internal int Attempts { get; private set; }
    internal int Confirmed { get; private set; }
    internal int Rejected { get; private set; }
    internal int Unconfirmed => Attempts - Confirmed - Rejected;
    internal bool Pending => pendingUntil != 0;

    internal static bool Enabled(bool rotation, bool option, bool pvp, uint zone, bool finished) =>
        rotation && option && pvp && zone == PvpIconFilter.SealRock && !finished;

    internal void Observe(long now, bool mounted)
    {
        if (Pending && now >= pendingUntil)
        {
            pendingUntil = 0;
            retryAt = now + 3000;
        }
        if (mounted && !wasMounted && Pending)
        {
            ++Confirmed;
            pendingUntil = 0;
        }
        if (wasMounted && !mounted)
        {
            dismountedAt = now;
            retryAt = now + 3000;
        }
        wasMounted = mounted;
    }

    internal bool ProtectOpening(long now) => dismountedAt != 0 && now - dismountedAt is >= 0 and < 1000;

    // A target can step briefly out of melee range between two attacks.
    internal void Attacked(long now) => retryAt = Math.Max(retryAt, now + 1500);

    internal bool CanRequest(long now, bool moving, bool busy) =>
        moving && !busy && !wasMounted && !Pending && now >= retryAt;

    internal void Submitted(long now, bool accepted)
    {
        ++Attempts;
        if (accepted) pendingUntil = now + 2500;
        else
        {
            ++Rejected;
            retryAt = now + 3000;
        }
    }

    internal string Summary => Attempts == 0 && EnemyHolds == 0 ? "" : Environment.NewLine +
        $"尘封秘岩自动骑乘　尝试 {Attempts}　确认上坐骑 {Confirmed}　本地拒绝 {Rejected}　未确认 {Unconfirmed}" +
        (EnemyHolds == 0 ? "" : $"　{EnemyRadius} 米内有敌人，跳过 {EnemyHolds} 次检查");
}
