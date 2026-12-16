namespace LocalToolkit;

internal sealed partial class PvpMatchStats
{
    // A subset of the main ledger. A numbered acknowledgment need not
    // contain damage and says nothing about the target's eventual death.
    internal Row Execution { get; } = new();
    internal string ExecutionText => $"斩杀技能　尝试 {Execution.Attempts}　游戏确认 {Execution.Confirmed}" +
        $"　拒绝 {Execution.LocalRejects + Execution.ServerRejects}　未确认 {Execution.Unknown}";

    internal ExecutionScope TrackExecution(long now, uint action) => new(this, now, action);

    // Submit and Receive run on the framework thread. Observe the synchronous
    // UseAction call only. Facing, probing and failed validation add no row.
    internal readonly ref struct ExecutionScope(PvpMatchStats stats, long now, uint action)
    {
        private readonly int attempts = stats.rows.GetValueOrDefault(action)?.Attempts ?? 0;
        private readonly int rejected = stats.rows.GetValueOrDefault(action)?.LocalRejects ?? 0;

        public void Dispose()
        {
            if (!stats.rows.TryGetValue(action, out var row) || row.Attempts != attempts + 1) return;
            ++stats.Execution.Attempts;
            if (row.LocalRejects > rejected)
            {
                ++stats.Execution.LocalRejects;
                return;
            }
            // Keep both copies identical for Waiting and Receive. Pending
            // requests with no usable sequence remain unconfirmed.
            if (stats.last is not { } request || request.At != now || request.Action != action ||
                stats.open.Count == 0 || stats.open[^1] != request) return;
            stats.last = stats.open[^1] = request with { Execution = true };
        }
    }

    // Called only after the main ledger consumes a matching request.
    private void RecordExecutionReply(Request request, Reply reply)
    {
        if (!request.Execution) return;
        if (reply.Error != 0) ++Execution.ServerRejects;
        else ++Execution.Confirmed;
    }
}
