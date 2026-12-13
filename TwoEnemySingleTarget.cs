namespace LocalToolkit;

public enum TwoEnemySingleTargetMode
{
    Off,
    Nearest,
    LowestHp,
}

internal readonly record struct TwoEnemyCandidate(ulong Id, float Distance, uint Health);

internal sealed class TwoEnemySingleTarget
{
    private const long RequiredMilliseconds = 5_000;
    private ulong firstId;
    private ulong secondId;
    private uint territory;
    private TwoEnemySingleTargetMode mode;
    private long since;
    private long lastObservation;

    internal ulong Observe(long now, uint territoryId, TwoEnemySingleTargetMode selectionMode,
        ReadOnlySpan<TwoEnemyCandidate> targets)
    {
        if (selectionMode is not (TwoEnemySingleTargetMode.Nearest or TwoEnemySingleTargetMode.LowestHp) ||
            targets.Length != 2 || !IsValid(targets[0]) || !IsValid(targets[1]) || targets[0].Id == targets[1].Id)
        {
            Reset();
            return 0;
        }

        var first = targets[0];
        var second = targets[1];
        if (first.Id > second.Id)
            (first, second) = (second, first);
        if (firstId != first.Id || secondId != second.Id || territory != territoryId ||
            mode != selectionMode || now < lastObservation)
        {
            firstId = first.Id;
            secondId = second.Id;
            territory = territoryId;
            mode = selectionMode;
            since = now;
        }
        lastObservation = now;

        if (now - since < RequiredMilliseconds)
            return 0;
        var comparison = selectionMode == TwoEnemySingleTargetMode.LowestHp
            ? (first.Health, first.Distance).CompareTo((second.Health, second.Distance))
            : (first.Distance, first.Health).CompareTo((second.Distance, second.Health));
        return comparison <= 0 ? first.Id : second.Id;
    }

    internal void Reset()
    {
        firstId = secondId = 0;
    }

    private static bool IsValid(TwoEnemyCandidate target) =>
        target.Id is not (0 or 0xE0000000 or ulong.MaxValue) &&
        target.Health != 0 && float.IsFinite(target.Distance) && target.Distance >= 0;
}
