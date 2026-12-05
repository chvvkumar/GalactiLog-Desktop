using System.Net;
using System.Net.Http.Headers;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Tests.TestSupport;
using Xunit;

namespace GalactiLog.Api.Tests;

// The key check in front of every route. A failure here is a route that answers without a key,
// a revoked key that still works, or a raw key that reached a log.
public class AuthTests
{
    private const string AnyRoute = "/api/v1/scan/status";

    [Fact]
    public async Task NoAuthorizationHeader_Is401WithABearerChallenge()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.GetAsync(AnyRoute, key: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal("Missing bearer token", await ApiTestHost.DetailAsync(response));
        Assert.Equal(0, host.Keys.Lookups);
    }

    [Theory]
    [InlineData("Basic", "dXNlcjpwYXNz")]
    [InlineData("Token", ApiTestHost.ReadKey)]
    public async Task AnotherScheme_Is401MissingBearerToken(string scheme, string value)
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Get, AnyRoute, key: null);
        request.Headers.Authorization = new AuthenticationHeaderValue(scheme, value);

        var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Missing bearer token", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task AnUnknownKey_Is401InvalidApiKey()
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.GetAsync(AnyRoute, key: "glg_0000000000000000000000000000000000000000");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal("Invalid API key", await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task ARevokedKey_StopsWorkingOnTheNextRequest()
    {
        await using var host = await ApiTestHost.StartAsync();
        host.Keys.Add(ApiTestHost.RevokedKey, new ApiCaller(Guid.NewGuid(), "soon revoked", CanWrite: false));
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync(AnyRoute, ApiTestHost.RevokedKey)).StatusCode);

        host.Keys.Revoke(ApiTestHost.RevokedKey);
        var response = await host.GetAsync(AnyRoute, ApiTestHost.RevokedKey);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Invalid API key", await ApiTestHost.DetailAsync(response));
    }

    [Theory]
    [InlineData("Bearer")]
    [InlineData("bearer")]
    [InlineData("BEARER")]
    public async Task AValidKey_IsAccepted_WhateverTheSchemesCase(string scheme)
    {
        await using var host = await ApiTestHost.StartAsync();
        var request = host.Request(HttpMethod.Get, AnyRoute, key: null);
        request.Headers.TryAddWithoutValidation("Authorization", $"{scheme} {ApiTestHost.ReadKey}");

        var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/targets")]
    [InlineData("/api/v1/stats")]
    [InlineData("/api/v1/no-such-route")]
    [InlineData("/mcp")]
    [InlineData("/")]
    [InlineData("/anything/else")]
    public async Task EveryPath_NeedsAKey_WhetherOrNotARouteIsThere(string path)
    {
        await using var host = await ApiTestHost.StartAsync();

        var response = await host.GetAsync(path, key: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task ARawKey_NeverReachesTheLog()
    {
        await using var host = await ApiTestHost.StartAsync();
        const string unknown = "glg_abcdefabcdefabcdefabcdefabcdefabcdefabcd";

        await host.GetAsync(AnyRoute, ApiTestHost.ReadKey);
        await host.GetAsync(AnyRoute, unknown);
        await host.GetAsync("/api/v1/targets", ApiTestHost.WriteKey);
        await host.SendJsonAsync(HttpMethod.Post, "/api/v1/scan", "", ApiTestHost.WriteKey);

        var log = host.Log.AllText;
        Assert.DoesNotContain(ApiTestHost.ReadKey, log, StringComparison.Ordinal);
        Assert.DoesNotContain(ApiTestHost.WriteKey, log, StringComparison.Ordinal);
        Assert.DoesNotContain(unknown, log, StringComparison.Ordinal);
        Assert.DoesNotContain("glg_", log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Bearer abc", true, "abc")]
    [InlineData("bearer   abc  ", true, "abc")]
    [InlineData("Bearer", false, "")]
    [InlineData("Bearer ", false, "")]
    [InlineData("", false, "")]
    [InlineData("abc", false, "")]
    [InlineData("Basic abc", false, "")]
    public void TryReadBearer_ReadsTheWebApplicationsWay(string header, bool expected, string expectedKey)
    {
        Assert.Equal(expected, ApiKeyAuthMiddleware.TryReadBearer(header, out var key));
        Assert.Equal(expectedKey, key);
    }
}
