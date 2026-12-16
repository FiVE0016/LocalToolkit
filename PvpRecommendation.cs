namespace LocalToolkit;

internal enum PvpRecommendationIssue { None, Busy, TargetChanged, Paused, Unresolved, PvePreset, PveAdjustment }

// Framework-thread only. The temporary target belongs to Wrath's recommendation
// for a single call. Nothing here has a reference to the game's target manager.
internal sealed class PvpRecommendation<T>(
    Func<T?> readOverride, Action<T?> writeOverride, Func<T?> readCurrent,
    Func<T, ulong> objectId, Func<uint, uint> recommend, Func<uint, uint> nativeAction) where T : class
{
    private bool evaluating;
    internal Func<uint, bool>? IsPve { get; set; }

    internal uint For(T enemy) => For(enemy, out _);

    internal uint For(T enemy, out PvpRecommendationIssue issue)
    {
        issue = PvpRecommendationIssue.Busy;
        if (evaluating || readOverride() != null) return 0;
        issue = PvpRecommendationIssue.TargetChanged;
        var id = objectId(enemy);
        if (id is 0 or 0xE0000000) return 0;
        evaluating = true;
        try
        {
            writeOverride(enemy);
            if (readCurrent() is not { } current || objectId(current) != id) return 0;
            var action = recommend(PvpTargetPolicy.SingleTarget);
            // A pause, disabled preset or unresolved custom button is not an action.
            if (readOverride() is not { } confirmed || objectId(confirmed) != id) return 0;
            if (action is 0 or >= PvpTargetPolicy.SingleTarget)
            {
                issue = action == 1_000_004 ? PvpRecommendationIssue.Paused : PvpRecommendationIssue.Unresolved;
                return 0;
            }
            if (IsPve?.Invoke(action) == true)
            {
                issue = PvpRecommendationIssue.PvePreset;
                return 0;
            }
            var adjusted = nativeAction(action);
            if (readOverride() is not { } after || objectId(after) != id) return 0;
            if (adjusted is 0 or >= PvpTargetPolicy.SingleTarget)
            {
                issue = PvpRecommendationIssue.Unresolved;
                return 0;
            }
            if (IsPve?.Invoke(adjusted) == true)
            {
                issue = PvpRecommendationIssue.PveAdjustment;
                return 0;
            }
            issue = PvpRecommendationIssue.None;
            return adjusted;
        }
        finally
        {
            try
            {
                // A nested plugin call may already have cleared or replaced it.
                if (readOverride() is { } owned && objectId(owned) == id) writeOverride(null);
            }
            finally { evaluating = false; }
        }
    }
}
