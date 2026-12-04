namespace LocalToolkit;

internal enum TargetBorrower { None, Lifestream, Questionable }
internal enum ManualLockRelease { None, TargetMissing, EnemyDisengaged }

internal sealed record BorrowedTarget(TargetBorrower Owner, ulong Id);

internal sealed class ManualTargetState
{
    private ulong locked;
    private BorrowedTarget? borrowed;
    private bool sawEnemyCombat;
    private long? emptySince;
    private long? disengagedSince;

    internal ulong Locked => Volatile.Read(ref locked);
    internal BorrowedTarget? Borrowed => Volatile.Read(ref borrowed);
    internal ulong Visible => Borrowed?.Id ?? Locked;

    internal void Select(ulong target)
    {
        EndBorrow();
        sawEnemyCombat = false;
        Volatile.Write(ref locked, target);
    }

    internal ulong Release()
    {
        EndBorrow();
        return Interlocked.Exchange(ref locked, 0);
    }

    internal void Borrow(TargetBorrower owner, ulong target)
    {
        emptySince = disengagedSince = null;
        Volatile.Write(ref borrowed, new(owner, target));
    }

    internal bool EndBorrow()
    {
        emptySince = disengagedSince = null;
        return Interlocked.Exchange(ref borrowed, null) != null;
    }

    internal bool TryReleaseOnDeath(ulong target, bool confirmedDead, bool enabled) =>
        enabled && confirmedDead && target != 0 && Interlocked.CompareExchange(ref locked, 0, target) == target;

    internal ManualLockRelease ObserveLock(ulong target, bool targetMissing, bool? enemyInCombat, long now)
    {
        if (target == 0 || Locked != target || Borrowed != null)
            return ManualLockRelease.None;

        sawEnemyCombat |= enemyInCombat == true;
        emptySince = targetMissing ? emptySince ?? now : null;
        disengagedSince = sawEnemyCombat && enemyInCombat == false ? disengagedSince ?? now : null;

        var reason = now - emptySince >= 450 ? ManualLockRelease.TargetMissing
            : now - disengagedSince >= 650 ? ManualLockRelease.EnemyDisengaged
            : ManualLockRelease.None;
        return reason != ManualLockRelease.None && Interlocked.CompareExchange(ref locked, 0, target) == target
            ? reason : ManualLockRelease.None;
    }

    internal bool AllowsChange(ulong requested, bool manual, bool visibleTargetAvailable)
    {
        return manual || requested == Visible || (requested == 0 && !visibleTargetAvailable);
    }
}
