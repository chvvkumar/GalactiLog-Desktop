using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GalactiLog.Api.Mcp;

internal static class McpErrors
{
    /// <summary>The tool-call filter that turns an <see cref="ApiException"/> into a failed tool
    /// result carrying its detail, so a model reads "Target not found" or "Write access required"
    /// rather than a generic failure it cannot act on.</summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> ReportRefusals(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next)
        => async (request, ct) =>
        {
            try
            {
                if (request.MatchedPrimitive is McpServerTool tool)
                {
                    CheckArguments(tool.ProtocolTool.InputSchema, request.Params?.Arguments);
                }

                return await next(request, ct);
            }
            catch (ApiException refusal)
            {
                return new CallToolResult
                {
                    IsError = true,
                    Content = [new TextContentBlock { Text = Explain(refusal) }],
                };
            }
        };

    // The detail is the REST route's, word for word, wherever it already tells a model what to
    // do. Two refusals do not: a bare "Not implemented" reads as a broken call worth retrying,
    // and "Write access required" does not say that the key is what lacks it.
    private static string Explain(ApiException refusal) => refusal.StatusCode switch
    {
        StatusCodes.Status501NotImplemented =>
            "Not implemented: this version of GalactiLog cannot answer this yet. Calling again will not help.",
        StatusCodes.Status403Forbidden when refusal.Detail == Pipeline.ApiCallerExtensions.WriteRequired =>
            "Write access required: the API key this connection uses is read-only. " +
            "Only the user can change that, in GalactiLog's settings.",
        _ => refusal.Detail,
    };

    // The arguments against the tool's own input schema, before the tool is invoked. Left to the
    // SDK, a missing argument or a string where a number belongs fails while it binds the
    // method's parameters, and all the model is told is "An error occurred invoking 'x'", which
    // names neither the argument nor the fault. This covers what the schemas here use: required
    // names and the JSON type of each value. Ranges and choices are the tools' own to refuse.
    private static void CheckArguments(JsonElement schema, IDictionary<string, JsonElement>? arguments)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array)
        {
            foreach (var name in required.EnumerateArray().Select(item => item.GetString()!))
            {
                if (arguments is null || !arguments.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
                {
                    throw ApiException.Validation($"{name} is required");
                }
            }
        }

        if (arguments is null || !schema.TryGetProperty("properties", out var properties))
        {
            return;
        }

        foreach (var (name, value) in arguments)
        {
            if (properties.TryGetProperty(name, out var property)
                && property.TryGetProperty("type", out var type)
                && !Fits(value, type, property))
            {
                var wanted = type.ValueKind == JsonValueKind.Array
                    ? type.EnumerateArray().First().GetString()
                    : type.GetString();
                throw ApiException.Validation(wanted switch
                {
                    "integer" => $"{name} must be a whole number, written without quotes",
                    "boolean" => $"{name} must be true or false, written without quotes",
                    "array" => $"{name} must be a list, for example [\"2026-03-14\"]",
                    _ => $"{name} must be a {wanted}",
                });
            }
        }
    }

    private static bool Fits(JsonElement value, JsonElement type, JsonElement property)
    {
        if (type.ValueKind == JsonValueKind.Array)
        {
            foreach (var one in type.EnumerateArray())
            {
                if (Fits(value, one, property))
                {
                    return true;
                }
            }

            return false;
        }

        return type.GetString() switch
        {
            "null" => value.ValueKind == JsonValueKind.Null,
            "string" => value.ValueKind == JsonValueKind.String,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "array" => value.ValueKind == JsonValueKind.Array
                && (!property.TryGetProperty("items", out var items)
                    || !items.TryGetProperty("type", out var itemType)
                    || value.EnumerateArray().All(item => Fits(item, itemType, items))),
            _ => true,
        };
    }
}
