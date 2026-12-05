using System.Net;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Tests.TestSupport;
using Xunit;

namespace GalactiLog.Api.Tests;

// The web application's two budgets: 120 requests per key per minute, and 30 rejected keys per
// client address per minute.
public class RateLimitTests
{
    private const string AnyRoute = "/api/v1/scan/status";

    [Fact]
    public async Task AKey_Gets120RequestsAWindow_ThenA429_ThenAFreshWindow()
    {
        await using var host = await ApiTestHost.StartAsync();

        for (var i = 0; i < ApiLimits.RequestsPerKey; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute)).StatusCode);
        }

        var refused = await host.GetAsync(AnyRoute);
        Assert.Equal((HttpStatusCode)429, refused.StatusCode);
        Assert.Equal("Rate limit exceeded", await ApiTestHost.DetailAsync(refused));

        // Another key has its own budget.
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute, ApiTestHost.WriteKey)).StatusCode);

        host.Time.Advance(ApiLimits.RateWindow);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute)).StatusCode);
    }

    [Fact]
    public async Task AnAddress_ThatSpendsItsBadKeyBudget_IsRefusedWithoutALookup_EvenWithAGoodKey()
    {
        await using var host = await ApiTestHost.StartAsync();

        // The web counts a miss after refusing it, so the budget is spent once the count passes
        // the limit: 31 misses each get a 401, and what follows gets a 429.
        for (var i = 0; i <= ApiLimits.BadKeysPerClient; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.GetAsync(AnyRoute, $"glg_bad{i}")).StatusCode);
        }

        var lookups = host.Keys.Lookups;
        var guess = await host.GetAsync(AnyRoute, "glg_onemore");
        var legitimate = await host.GetAsync(AnyRoute, ApiTestHost.ReadKey);

        Assert.Equal((HttpStatusCode)429, guess.StatusCode);
        Assert.Equal("Too many invalid API keys", await ApiTestHost.DetailAsync(guess));
        Assert.Equal("Bearer", guess.Headers.WwwAuthenticate.ToString());
        Assert.Equal((HttpStatusCode)429, legitimate.StatusCode);
        Assert.Equal(lookups, host.Keys.Lookups);

        host.Time.Advance(ApiLimits.RateWindow);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute, ApiTestHost.ReadKey)).StatusCode);
    }

    [Fact]
    public async Task AMissingToken_DoesNotSpendTheBadKeyBudget()
    {
        await using var host = await ApiTestHost.StartAsync();

        for (var i = 0; i < ApiLimits.BadKeysPerClient + 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.GetAsync(AnyRoute, key: null)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute)).StatusCode);
    }

    [Fact]
    public async Task ARestart_DoesNotHandOutAFreshBudget()
    {
        await using var host = await ApiTestHost.StartAsync();
        for (var i = 0; i < ApiLimits.RequestsPerKey; i++)
        {
            await host.GetAsync(AnyRoute);
        }

        var status = await host.Server.StartAsync(new ApiServerOptions { Enabled = true, Port = 0 });
        using var client = new HttpClient { BaseAddress = new Uri(status.Endpoints[0]) };
        var request = host.Request(HttpMethod.Get, AnyRoute);

        Assert.Equal((HttpStatusCode)429, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public void Counters_CountPerBucket_AndForgetAtTheWindowsEnd()
    {
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var counters = new WindowCounters(time, TimeSpan.FromSeconds(60));

        Assert.False(counters.Hit("a", limit: 2));
        Assert.False(counters.Hit("a", limit: 2));
        Assert.False(counters.IsSpent("a", limit: 2));
        Assert.True(counters.Hit("a", limit: 2));
        Assert.True(counters.IsSpent("a", limit: 2));
        Assert.False(counters.IsSpent("b", limit: 2));

        // The window starts at the first hit and is not extended by later ones.
        time.Advance(TimeSpan.FromSeconds(59));
        Assert.True(counters.IsSpent("a", limit: 2));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(counters.IsSpent("a", limit: 2));
        Assert.False(counters.Hit("a", limit: 2));
    }

    [Fact]
    public void Counters_DropExpiredBuckets_SoTheTableStaysBounded()
    {
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var counters = new WindowCounters(time, TimeSpan.FromSeconds(60));
        for (var i = 0; i < 5000; i++)
        {
            counters.Hit($"badkey:10.0.{i / 256}.{i % 256}", limit: 30);
        }

        time.Advance(TimeSpan.FromSeconds(61));
        counters.Hit("one more", limit: 30);

        Assert.Equal(1, counters.BucketCount);
    }
}
