using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using GalactiLog.Api.Mcp;

namespace GalactiLog.Api.Tests.TestSupport;

// The MCP endpoint as a client speaks it: one JSON-RPC message POSTed to /mcp with a bearer key,
// answered with one JSON message or with an event stream that carries it.
internal static class McpClient
{
    public static async Task<JsonElement> RpcAsync(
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
        Xunit.Assert.True(response.IsSuccessStatusCode, $"{method} answered {(int)response.StatusCode}: {text}");
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            text = text.Split('\n')
                .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Select(line => line["data:".Length..].Trim())
                .Last(line => line.Length > 0);
        }

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    /// <summary>Every tool the server lists, by name.</summary>
    public static async Task<Dictionary<string, JsonElement>> ToolsAsync(ApiTestHost host, string? key = ApiTestHost.ReadKey)
    {
        var message = await RpcAsync(host, "tools/list", key: key);
        return message.GetProperty("result").GetProperty("tools").EnumerateArray()
            .ToDictionary(tool => tool.GetProperty("name").GetString()!, tool => tool, StringComparer.Ordinal);
    }

    /// <summary>Calls a tool with a JSON object of arguments and returns the whole answer.</summary>
    public static Task<JsonElement> CallAsync(ApiTestHost host, string tool, string arguments = "{}", string? key = ApiTestHost.ReadKey)
        => RpcAsync(host, "tools/call", $$"""{"name":"{{tool}}","arguments":{{arguments}}}""", key);

    /// <summary>Calls a tool that must succeed and returns the JSON it answered with.</summary>
    public static async Task<JsonElement> ResultAsync(ApiTestHost host, string tool, string arguments = "{}", string? key = ApiTestHost.ReadKey)
    {
        var message = await CallAsync(host, tool, arguments, key);
        Xunit.Assert.False(IsError(message), $"{tool} failed: {message}");
        using var document = JsonDocument.Parse(Text(message));
        return document.RootElement.Clone();
    }

    /// <summary>Calls a tool that must fail as a tool result, and returns the text the model reads.</summary>
    public static async Task<string> ErrorAsync(ApiTestHost host, string tool, string arguments = "{}", string? key = ApiTestHost.ReadKey)
    {
        var message = await CallAsync(host, tool, arguments, key);
        Xunit.Assert.True(message.TryGetProperty("result", out _), $"{tool} failed the protocol instead of the call: {message}");
        Xunit.Assert.True(IsError(message), $"{tool} did not fail: {message}");
        return Text(message);
    }

    public static string Text(JsonElement message)
        => message.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;

    public static bool IsError(JsonElement message)
        => message.GetProperty("result").TryGetProperty("isError", out var flag) && flag.ValueKind == JsonValueKind.True;

    public static IEnumerable<string> Names(JsonElement value) => value.EnumerateObject().Select(property => property.Name);
}
