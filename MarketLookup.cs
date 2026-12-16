namespace LocalToolkit;

internal readonly record struct MarketView(MarketResult First, MarketResult? HighQuality);

// Only Poll touches the cache. The network workers never access Dalamud or the UI.
internal sealed class MarketLookup(Func<uint, bool?, CancellationToken, Task<MarketResult>> fetch) : IDisposable
{
    internal const int HoverMs = 240;
    internal const int IntervalMs = 550;
    internal const int Capacity = 128;

    private readonly record struct Key(uint Item, bool? Hq);
    private sealed record Request(Key Key, long Start, Task<MarketResult> Work, CancellationTokenSource Cancel);
    private readonly Dictionary<Key, (MarketResult Value, long Until)> cache = [];
    private readonly Request?[] pending = new Request?[2];
    private (uint Item, bool Split) hovered;
    private long hoveredSince, nextRequest, backoffUntil;
    private bool disposed;

    internal MarketView? Poll(uint item, bool split, long now)
    {
        if (disposed) return null;
        Collect(now);
        if ((item, split) != hovered)
        {
            hovered = (item, split);
            hoveredSince = now;
        }
        if (item == 0 || now - hoveredSince < HoverMs) return null;
        // Both quality requests share one throttle window but complete independently.
        var ready = now >= nextRequest;
        var first = Read(new(item, split ? false : null), 0, ready, now);
        var hq = split ? Read(new(item, true), 1, ready, now) : null;
        return new(first, hq);
    }

    private MarketResult Read(Key key, int lane, bool ready, long now)
    {
        if (cache.TryGetValue(key, out var match))
        {
            if (now < match.Until) return match.Value;
            cache.Remove(key);
        }
        if (now < backoffUntil) return MarketResult.Limited;
        if (ready)
        {
            if (pending[lane] is not { } previous)
            {
                var cancel = new CancellationTokenSource();
                nextRequest = now + IntervalMs;
                pending[lane] = new(key, now, fetch(key.Item, key.Hq, cancel.Token), cancel);
            }
            else if (previous.Key != key && !previous.Cancel.IsCancellationRequested)
                previous.Cancel.Cancel();
        }
        return MarketResult.Loading;
    }

    private void Collect(long now)
    {
        for (var i = 0; i < pending.Length; ++i)
        {
            if (pending[i] is not { Work.IsCompleted: true } job) continue;
            pending[i] = null;
            var cancelled = job.Cancel.IsCancellationRequested;
            job.Cancel.Dispose();
            if (job.Work.IsFaulted) _ = job.Work.Exception;
            if (cancelled) continue;
            var result = job.Work.IsCompletedSuccessfully ? job.Work.Result : MarketResult.Unavailable;
            if (result.BackoffMs > 0) backoffUntil = Math.Max(backoffUntil, now + result.BackoffMs);
            if (result.CacheMs <= 0 || job.Start + result.CacheMs <= now) continue;
            if (cache.Count >= Capacity) cache.Remove(cache.MinBy(pair => pair.Value.Until).Key);
            cache[job.Key] = (result, job.Start + result.CacheMs);
        }
    }

    internal void Reset()
    {
        hovered = default;
        foreach (var job in pending)
        {
            job?.Cancel.Cancel();
            job?.Cancel.Dispose();
        }
        Array.Clear(pending);
        cache.Clear();
    }

    public void Dispose()
    {
        disposed = true;
        Reset();
    }
}
