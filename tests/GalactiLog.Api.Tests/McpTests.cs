using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GalactiLog.Api.Mcp;
using GalactiLog.Api.Mcp.Tools;
using GalactiLog.Api.Ports;
using GalactiLog.Api.Tests.TestSupport;
using Xunit;

namespace GalactiLog.Api.Tests;

// The MCP endpoint over real HTTP, as a client speaks it: a JSON-RPC message POSTed to /mcp
// with a bearer key. A failure here is an assistant that cannot connect, or one that was handed
// a write tool nobody switched on.
public class McpTests
{
    private static ApiServerOptions Options(bool notes = false, bool scan = false, bool mcp = true)
        => new() { Enabled = true, Port = 0, McpEnabled = mcp, McpAllowNotes = notes, McpAllowScan = scan };

    private static async Task<(HttpResponseMessage Response, JsonElement? Message)> RpcAsync(
        ApiTestHost host, string method, string? parameters = null, string? key = ApiTestHost.ReadKey)
    {
        var request = host.Request(HttpMethod.Post, McpSetup.Path, key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var body = parameters is null
            ? $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}"""
            : $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{parameters}}}""";
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        var response = await host.Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode || text.Length == 0)
        {
            return (response, null);
        }

        // Streamable HTTP answers either with one JSON message or with a server-sent event
        // stream whose data lines carry it.
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            text = text.Split('\n')
                .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Select(line => line["data:".Length..].Trim())
                .Last(line => line.Length > 0);
        }

        using var document = JsonDocument.Parse(text);
        return (response, document.RootElement.Clone());
    }

    private const string Initialize =
        """{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"api-tests","version":"1.0"}}""";

    private static async Task<List<string>> ToolNamesAsync(ApiTestHost host)
    {
        var (_, message) = await RpcAsync(host, "tools/list");
        return [.. message!.Value.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)
            .Order(StringComparer.Ordinal)];
    }

    private static string CallText(JsonElement message)
        => message.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;

    private static bool IsError(JsonElement message)
        => message.GetProperty("result").TryGetProperty("isError", out var flag) && flag.ValueKind == JsonValueKind.True;

    [Fact]
    public async Task Initialize_WithAKey_AnswersAsGalactiLog_WithTools()
    {
        await using var host = await ApiTestHost.StartAsync(Options());

        var (response, message) = await RpcAsync(host, "initialize", Initialize);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = message!.Value.GetProperty("result");
        Assert.Equal("galactilog", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));
        Assert.False(string.IsNullOrEmpty(result.GetProperty("protocolVersion").GetString()));

        // Stateless: no session is minted, so there is none to steal or to outlive a revoked key.
        Assert.False(response.Headers.Contains("Mcp-Session-Id"));
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized, "Missing bearer token")]
    [InlineData("glg_0000000000000000000000000000000000000000", HttpStatusCode.Unauthorized, "Invalid API key")]
    public async Task Initialize_WithoutAGoodKey_Is401_LikeAnyOtherRoute(string? key, HttpStatusCode expected, string detail)
    {
        await using var host = await ApiTestHost.StartAsync(Options());

        var (response, _) = await RpcAsync(host, "initialize", Initialize, key);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal(detail, await ApiTestHost.DetailAsync(response));
    }

    [Fact]
    public async Task TheEndpoint_IsBehindTheHostAndOriginRules()
    {
        await using var host = await ApiTestHost.StartAsync(Options());
        var request = host.Request(HttpMethod.Post, McpSetup.Path);
        request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
        request.Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json");

        var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ByDefault_OnlyReadToolsAreOffered()
    {
        await using var host = await ApiTestHost.StartAsync(Options());

        var names = await ToolNamesAsync(host);

        Assert.Contains("get_scan_status", names);
        Assert.DoesNotContain("update_notes", names);
        Assert.DoesNotContain("start_scan", names);
        Assert.All(names, name => Assert.Matches("^(get|list|search)_", name));
    }

    [Theory]
    [InlineData(true, false, "update_notes")]
    [InlineData(false, true, "start_scan")]
    public async Task AWriteTool_IsOfferedOnlyUnderItsOwnSetting(bool notes, bool scan, string expected)
    {
        await using var host = await ApiTestHost.StartAsync(Options(notes, scan));

        var names = await ToolNamesAsync(host);

        Assert.Contains(expected, names);
        Assert.Single(names, name => !Regex.IsMatch(name, "^(get|list|search)_"));
    }

    [Fact]
    public async Task TheListedTools_AreTheSame_WhicheverKeyAsks()
    {
        // The setting decides what exists; the key decides who may call it.
        await using var host = await ApiTestHost.StartAsync(Options(notes: true, scan: true));
        var (_, asRead) = await RpcAsync(host, "tools/list", key: ApiTestHost.ReadKey);
        var (_, asWrite) = await RpcAsync(host, "tools/list", key: ApiTestHost.WriteKey);

        Assert.Equal(15, asRead!.Value.GetProperty("result").GetProperty("tools").GetArrayLength());
        Assert.Equal(15, asWrite!.Value.GetProperty("result").GetProperty("tools").GetArrayLength());
    }

    [Fact]
    public async Task AReadTool_Called_ReturnsTheRestRoutesJson()
    {
        await using var host = await ApiTestHost.StartAsync(Options());
        host.Scan.Status = new ScanStatusSnapshot("ingesting", Running: true, PendingRescan: true, Total: 120, Completed: 30);

        var (response, message) = await RpcAsync(host, "tools/call", """{"name":"get_scan_status","arguments":{}}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(IsError(message!.Value));
        using var status = JsonDocument.Parse(CallText(message.Value));
        Assert.Equal("ingesting", status.RootElement.GetProperty("state").GetString());
        Assert.True(status.RootElement.GetProperty("pending_rescan").GetBoolean());
        Assert.Equal(30, status.RootElement.GetProperty("completed").GetInt32());

        using var rest = JsonDocument.Parse(await (await host.GetAsync("/api/v1/scan/status")).Content.ReadAsStringAsync());
        Assert.Equal(
            rest.RootElement.EnumerateObject().Select(property => property.Name),
            status.RootElement.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public async Task AWriteTool_ThatIsSwitchedOff_CannotBeCalled_EvenWithAWriteKey()
    {
        await using var host = await ApiTestHost.StartAsync(Options(scan: false));

        var (_, message) = await RpcAsync(host, "tools/call", """{"name":"start_scan","arguments":{}}""", ApiTestHost.WriteKey);

        Assert.True(message is null || message.Value.TryGetProperty("error", out _) || IsError(message.Value));
        Assert.Equal(0, host.Scan.Requests);
    }

    [Fact]
    public async Task AWriteTool_CalledWithAReadKey_FailsWithWriteAccessRequired_AndDoesNothing()
    {
        await using var host = await ApiTestHost.StartAsync(Options(scan: true));

        var (response, message) = await RpcAsync(host, "tools/call", """{"name":"start_scan","arguments":{}}""", ApiTestHost.ReadKey);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(IsError(message!.Value));
        Assert.StartsWith("Write access required", CallText(message.Value), StringComparison.Ordinal);
        Assert.Equal(0, host.Scan.Requests);
    }

    [Fact]
    public async Task AWriteTool_CalledWithAWriteKey_Runs()
    {
        await using var host = await ApiTestHost.StartAsync(Options(scan: true));

        var (_, message) = await RpcAsync(host, "tools/call", """{"name":"start_scan","arguments":{}}""", ApiTestHost.WriteKey);

        Assert.False(IsError(message!.Value));
        Assert.Equal("""{"status":"started"}""", CallText(message.Value));
        Assert.Equal(1, host.Scan.Requests);
    }

    [Fact]
    public async Task ARefusalFromAService_ReachesTheModelAsItsText()
    {
        await using var host = await ApiTestHost.StartAsync(Options(scan: true));
        host.Scan.NextResult = ScanRequestResult.Refused("No library folder is configured.");

        var (_, message) = await RpcAsync(host, "tools/call", """{"name":"start_scan","arguments":{}}""", ApiTestHost.WriteKey);

        Assert.True(IsError(message!.Value));
        Assert.Equal("No library folder is configured.", CallText(message.Value));
    }

    [Fact]
    public async Task UpdateNotes_ChecksTheKeyBeforeItsArguments()
    {
        await using var host = await ApiTestHost.StartAsync(Options(notes: true));
        const string call = """{"name":"update_notes","arguments":{"target_id":"not-a-uuid","notes":"x"}}""";

        var (_, asRead) = await RpcAsync(host, "tools/call", call, ApiTestHost.ReadKey);
        var (_, asWrite) = await RpcAsync(host, "tools/call", call, ApiTestHost.WriteKey);

        Assert.StartsWith("Write access required", CallText(asRead!.Value), StringComparison.Ordinal);
        Assert.StartsWith("target_id must be a UUID", CallText(asWrite!.Value), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithMcpSwitchedOff_TheEndpointIsNotThere_AndTheRestApiStillIs()
    {
        await using var host = await ApiTestHost.StartAsync(Options(mcp: false));

        var (response, _) = await RpcAsync(host, "initialize", Initialize);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/api/v1/scan/status")).StatusCode);
    }

    [Fact]
    public async Task McpRequests_CountAgainstTheKeysBudget()
    {
        await using var host = await ApiTestHost.StartAsync(Options());
        for (var i = 0; i < ApiLimits.RequestsPerKey; i++)
        {
            await host.GetAsync("/api/v1/scan/status");
        }

        var (response, _) = await RpcAsync(host, "tools/list");

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
    }

    [Fact]
    public void TheCatalog_RegistersWriteToolsOnlyUnderTheirSettings()
    {
        Assert.Equal(
            [typeof(TargetReadTools), typeof(LibraryReadTools), typeof(ScanReadTools)],
            McpToolCatalog.ToolTypes(Options()));
        Assert.Contains(typeof(NotesWriteTools), McpToolCatalog.ToolTypes(Options(notes: true)));
        Assert.DoesNotContain(typeof(ScanWriteTools), McpToolCatalog.ToolTypes(Options(notes: true)));
        Assert.Contains(typeof(ScanWriteTools), McpToolCatalog.ToolTypes(Options(scan: true)));
        Assert.DoesNotContain(typeof(NotesWriteTools), McpToolCatalog.ToolTypes(Options(scan: true)));
    }
}
