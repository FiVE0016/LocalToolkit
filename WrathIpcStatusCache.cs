namespace LocalToolkit;

internal enum WrathIpcAvailability { Pending, Enabled, Disabled, Unavailable }

internal sealed record WrathIpcRefresh(bool Enabled, Exception? Failure)
{
    internal long ElapsedMilliseconds { get; init; }
}

// Tick and Dispose are owned by the framework thread. The worker only publishes a completed result.
internal sealed class WrathIpcStatusCache(Func<CancellationToken, Task<bool>> fetch, bool? cached) : IDisposable
{
    private const long SuccessInterval = 45 * 60_000;
    private const long RetryInterval = 60_000;
    private readonly CancellationTokenSource cancellation = new();
    private WrathIpcRefresh? completed;
    private volatile WrathIpcAvailability status = cached switch
    {
        true => WrathIpcAvailability.Enabled,
        false => WrathIpcAvailability.Disabled,
        _ => WrathIpcAvailability.Pending,
    };
    private bool refreshing;
    private bool disposed;
    private long nextRefresh;

    internal WrathIpcAvailability Status => status;

    internal WrathIpcRefresh? Tick(long now)
    {
        if (disposed)
            return null;

        if (Interlocked.Exchange(ref completed, null) is { } result)
        {
            refreshing = false;
            nextRefresh = now + (result.Failure == null ? SuccessInterval : RetryInterval);
            // Wrath's first transport failure defaults to enabled. A later failure keeps the last decision.
            var enabled = result.Failure == null ? result.Enabled : status != WrathIpcAvailability.Disabled;
            status = enabled ? WrathIpcAvailability.Enabled : WrathIpcAvailability.Disabled;
            return result with { Enabled = enabled };
        }

        if (!refreshing && now >= nextRefresh)
        {
            refreshing = true;
            var token = cancellation.Token;
            _ = Task.Run(async () =>
            {
                if (token.IsCancellationRequested)
                    return;
                var started = Environment.TickCount64;
                WrathIpcRefresh result;
                try { result = new(await fetch(token).ConfigureAwait(false), null); }
                catch (Exception error) { result = new(false, error); }
                if (!token.IsCancellationRequested)
                    Volatile.Write(ref completed, result with { ElapsedMilliseconds = Environment.TickCount64 - started });
            });
        }
        return null;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        status = WrathIpcAvailability.Unavailable;
        _ = CancelAsync(cancellation);
    }

    private static async Task CancelAsync(CancellationTokenSource source)
    {
        try { await source.CancelAsync().ConfigureAwait(false); }
        catch (AggregateException) { }
        finally { source.Dispose(); }
    }
}
