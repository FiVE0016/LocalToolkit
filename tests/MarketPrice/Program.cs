using System.Net;
using System.Net.Http.Headers;
using System.Text;
using LocalToolkit;

var checks = 0;
void Check(bool ok, string test)
{
    if (!ok) throw new Exception(test);
    ++checks;
}

static MarketResult Parse(string data, bool? hq = null) =>
    MarketPrices.Parse(23167, hq, Encoding.UTF8.GetBytes(data));

static string Offer(int price, bool high = false, int qty = 1, string world = "延夏") =>
    $$"""{"pricePerUnit":{{price}},"quantity":{{qty}},"worldName":"{{world}}","hq":{{(high ? "true" : "false")}}}""";

static string Data(params string[] rows) =>
    $$"""{"itemID":23167,"regionName":"中国","listings":[{{string.Join(",", rows)}}]}""";

var raw = Data(Offer(400), Offer(16, true, 99), Offer(30), Offer(16, true, 99), Offer(42),
    Offer(27, false, 10, "水晶塔"), Offer(90));
var result = Parse(raw);
Check(result.Listings.Select(r => r.Price).SequenceEqual([16, 16, 27, 30, 42]), "cheapest five across China");
Check(result.Listings[0] == result.Listings[1] && result.Listings[0].Quantity == 99, "identical separate stacks");
Check(result.Listings[2] == new MarketListing(27, "水晶塔", false, 10), "per-unit fields");
Check(Parse(Data()) == MarketResult.Empty, "no listings");
Check(Parse(Data(Offer(0), Offer(-1), Offer(1, qty: 0), Offer(5, world: ""), Offer(3, qty: 9999)))
    .Listings.Single().Price == 3, "skip malformed rows, allow crystals");
Check(Parse(Data(Offer(0))) == MarketResult.Unavailable, "corrupt result is not out of stock");
Check(Parse(raw.Replace("中国", "繁中服")) == MarketResult.Unavailable, "different region rejected");
Check(Parse(raw.Replace("23167", "123")) == MarketResult.Unavailable, "wrong item rejected");
Check(Parse(raw, true) == MarketResult.Unavailable && Parse(raw, false) == MarketResult.Unavailable,
    "unexpected mixed response never shown as single quality");
var low = Parse(Data(Offer(92), Offer(120)), false);
var high = Parse(Data(Offer(40, true)), true);
Check(low.Listings.Length == 2 && high.Listings.Length == 1, "short groups never padded");

var calls = new List<(uint Id, bool? High, TaskCompletionSource<MarketResult> Job, CancellationToken Cancel)>();
using var lookup = new MarketLookup((id, hq, token) =>
{
    var job = new TaskCompletionSource<MarketResult>();
    calls.Add((id, hq, job, token));
    return job.Task;
});
Check(lookup.Poll(23167, true, 0) == null && lookup.Poll(23167, true, 239) == null && calls.Count == 0, "hover debounce");
Check(lookup.Poll(23167, true, 240) == new MarketView(MarketResult.Loading, MarketResult.Loading) &&
    calls.Count == 2 && calls[0].High == false && calls[1].High == true, "two filtered requests");
calls[1].Job.SetResult(high);
Check(lookup.Poll(23167, true, 250) == new MarketView(MarketResult.Loading, high), "HQ first");
calls[0].Job.SetResult(low);
Check(lookup.Poll(23167, true, 260) == new MarketView(low, high), "separate prices");
Check(lookup.Poll(23167, true, 790) == new MarketView(low, high) && calls.Count == 2, "cache hit");
Check(lookup.Poll(23167, false, 800) == null && lookup.Poll(23167, false, 1040) ==
    new MarketView(MarketResult.Loading, null) && calls.Count == 3 && calls[2].High == null, "switch to mixed mode");
Check(lookup.Poll(2, false, 1060) == null, "new hover clears prices immediately");
calls[2].Job.SetResult(result);
Check(lookup.Poll(2, false, 1300) == new MarketView(MarketResult.Loading, null) &&
    calls.Count == 3, "late reply for a different item cannot leak, throttle active");
lookup.Poll(2, false, 1590);
Check(calls.Count == 4 && calls[3].Id == 2 && calls[3].High == null, "one call for non-HQ item");
calls[3].Job.SetResult(MarketResult.Empty);
Check(lookup.Poll(2, false, 1600) == new MarketView(MarketResult.Empty, null), "empty message");
Check(lookup.Poll(0, false, 1700) == null, "hidden tooltip");
lookup.Poll(23167, true, 2000);
Check(lookup.Poll(23167, true, 2240) == new MarketView(low, high) && calls.Count == 4, "switching back reuses both entries");
Check(lookup.Poll(23167, true, 60240) == new MarketView(MarketResult.Loading, MarketResult.Loading) && calls.Count == 6,
    "refresh expires both without stale rows");
calls[4].Job.SetResult(MarketResult.Unavailable);
calls[5].Job.SetResult(high);
Check(lookup.Poll(23167, true, 60300) == new MarketView(MarketResult.Unavailable, high), "one failed group does not hide other prices");
lookup.Poll(23167, true, 72240);
Check(calls.Count == 7 && calls[6].High == false, "retry only failed quality");
lookup.Poll(10, false, 72600);
lookup.Poll(10, false, 72840);
Check(calls[6].Cancel.IsCancellationRequested, "cancel superseded slow request");
calls[6].Job.SetResult(low);
lookup.Poll(10, false, 72900);
Check(calls.Count == 8 && calls[7].Id == 10, "fetch latest item after obsolete reply");
calls[7].Job.SetResult(MarketResult.Limited with { BackoffMs = 30000 });
lookup.Poll(2, false, 73000);
Check(lookup.Poll(2, false, 74000)?.First == MarketResult.Limited && calls.Count == 8, "global backoff");
lookup.Poll(2, false, 103001);
lookup.Reset();
Check(calls.Count == 9 && calls[8].Cancel.IsCancellationRequested, "disable cancels work");
lookup.Dispose();
Check(lookup.Poll(23167, true, 105000) == null, "unload stops polling");

foreach (var quality in new bool?[] { true, false, null })
{
    var target = "";
    using var fake = new HttpClient(new Stub(req =>
    {
        target = req.RequestUri!.AbsoluteUri;
        return new(HttpStatusCode.OK) { Content = new StringContent(Data(Offer(50, quality == true))) };
    }));
    var prices = await MarketPrices.FetchAsync(fake, 23167, quality, default);
    Check(target.StartsWith("https://universalis.app/api/v2/China/23167?listings=5&entries=0&") &&
        !target.Contains("retainer") && target.Contains("&fields=itemID,regionName,listings.pricePerUnit") &&
        (quality.HasValue ? target.Contains(quality.Value ? "&hq=true&" : "&hq=false&") : !target.Contains("&hq=")) &&
        prices.Listings.Length == 1, "request scope, fields and quality");
}
using (var limit = new HttpClient(new Stub(_ => new(HttpStatusCode.TooManyRequests)
    { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(40)) } })))
    Check((await MarketPrices.FetchAsync(limit, 23167, null, default)).BackoffMs == 40000, "respect retry-after");
using (var bad = new HttpClient(new Stub(_ => new(HttpStatusCode.OK) { Content = new StringContent("<not-json>") })))
    Check(await MarketPrices.FetchAsync(bad, 23167, true, default) == MarketResult.Unavailable, "malformed endpoint reply");
PlacementTests.Run(Check);
Console.WriteLine($"MarketPrice: {checks} checks passed");

if (args.Contains("--live"))
{
    using var http = MarketPrices.CreateClient();
    foreach (var (id, filter) in new (uint, bool?)[] { (23167, false), (23167, true), (23167, null), (2, null) })
    {
        var answer = await MarketPrices.FetchAsync(http, id, filter, default);
        Check(answer.Listings.Length is > 0 and <= 5 && answer.Listings.All(r => filter == null || r.Hq == filter) &&
            answer.Listings.SequenceEqual(answer.Listings.OrderBy(r => r.Price)), "live response " + id + " " + answer.Message);
        Console.WriteLine($"China item {id} {filter?.ToString() ?? "mixed"}: {answer.Listings.Length} listings");
        await Task.Delay(550);
    }
}

sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(response(request));
}
