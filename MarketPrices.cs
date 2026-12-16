using System.Net;
using System.Text.Json;

namespace LocalToolkit;

internal readonly record struct MarketListing(int Price, string World, bool Hq, int Quantity);

internal sealed record MarketResult(MarketListing[] Listings, string? Message, int CacheMs, int BackoffMs = 0)
{
    internal static readonly MarketResult Loading = new([], "正在查询…", 0);
    internal static readonly MarketResult Unavailable = new([], "暂时无法查询", 12000);
    internal static readonly MarketResult Empty = new([], "暂无在售记录", 25000);
    internal static readonly MarketResult Limited = new([], "查询受限，稍后重试", 0);
}

internal static class MarketPrices
{
    internal const int Limit = 5;

    // Region-wide active listings. Do not request sellers, sales history or player data.
    private static string Url(uint item, bool? hq) =>
        $"https://universalis.app/api/v2/China/{item}?listings={Limit}&entries=0" +
        (hq switch { true => "&hq=true", false => "&hq=false", _ => "" }) +
        "&fields=itemID,regionName,listings.pricePerUnit,listings.worldName,listings.hq,listings.quantity";

    internal static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
        }) { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 64 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LocalToolkit/1.0 (FFXIV; market-prices)");
        return http;
    }

    internal static async Task<MarketResult> FetchAsync(HttpClient http, uint item, bool? hq, CancellationToken token)
    {
        try
        {
            using var response = await http.GetAsync(Url(item, hq), token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests ||
                response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Headers.RetryAfter != null)
            {
                var retry = response.Headers.RetryAfter;
                var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromMinutes(1);
                return MarketResult.Limited with { BackoffMs = (int)Math.Clamp(delay.TotalMilliseconds, 5000, 3600000) };
            }
            if (!response.IsSuccessStatusCode) return MarketResult.Unavailable;
            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            return Parse(item, hq, bytes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return MarketResult.Unavailable; }
    }

    internal static MarketResult Parse(uint item, bool? hq, ReadOnlyMemory<byte> json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("itemID", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetUInt32(out var actual) || actual != item ||
            !root.TryGetProperty("regionName", out var region) || region.ValueKind != JsonValueKind.String || region.GetString() is not ("中国" or "China") ||
            !root.TryGetProperty("listings", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return MarketResult.Unavailable;
        if (rows.GetArrayLength() == 0) return MarketResult.Empty;

        var valid = new List<MarketListing>(Limit);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("pricePerUnit", out var p) || p.ValueKind != JsonValueKind.Number ||
                !p.TryGetInt32(out var price) || price <= 0 ||
                !row.TryGetProperty("quantity", out var q) || q.ValueKind != JsonValueKind.Number ||
                !q.TryGetInt32(out var quantity) || quantity is <= 0 or > 9999 ||
                !row.TryGetProperty("worldName", out var w) || w.ValueKind != JsonValueKind.String ||
                w.GetString() is not { Length: > 0 and <= 16 } name || !name.All(char.IsLetterOrDigit) ||
                !row.TryGetProperty("hq", out var h) || h.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                continue;
            if (hq.HasValue && h.GetBoolean() != hq.Value) return MarketResult.Unavailable;
            valid.Add(new(price, name, h.GetBoolean(), quantity));
        }
        if (valid.Count == 0) return MarketResult.Unavailable;
        // Multiple stacks from the same world can legitimately have identical prices.
        return new(valid.OrderBy(r => r.Price).Take(Limit).ToArray(), null, 60000);
    }
}
