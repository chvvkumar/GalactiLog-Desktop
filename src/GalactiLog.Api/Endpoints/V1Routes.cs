using System.Globalization;
using GalactiLog.Api.Pipeline;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GalactiLog.Api.Endpoints;

/// <summary>
/// The REST surface: the web application's <c>/api/v1</c> paths, parameters and status codes
/// (<c>backend/app/api/v1/routes.py</c>), one endpoints file per area. The two telescope
/// pointing routes are deliberately absent.
/// </summary>
/// <remarks>
/// Authentication is not a route's business: the key check sits in front of every route the
/// server maps. A route that changes something adds <see cref="RequireWriteKey{TBuilder}"/>, and
/// that is all it adds.
/// </remarks>
public static class V1Routes
{
    public const string Prefix = "/api/v1";

    /// <summary>Maps every area under <see cref="Prefix"/>.</summary>
    public static IEndpointRouteBuilder MapV1(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup(Prefix);
        v1.MapTargetsEndpoints();
        v1.MapLibraryEndpoints();
        v1.MapScanEndpoints();
        v1.MapNotesEndpoints();
        return app;
    }

    /// <summary>Marks a route as a write: a key without write access gets 403
    /// <c>Write access required</c> before the handler runs.</summary>
    public static TBuilder RequireWriteKey<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(WriteKeyRequiredMetadata.Instance);
}

/// <summary>
/// What a route reads from its path, query and body, each with the refusal the web gives for a
/// bad one. A handler calls these before it calls its service, so a service only ever sees
/// values that are already in range.
/// </summary>
public static class V1Params
{
    /// <summary>A path id. 422 when it is not a UUID, as the web's path validation answers.</summary>
    public static Guid Id(string raw, string name = "target_id")
        => Guid.TryParse(raw, out var id) ? id : throw ApiException.Validation($"{name} must be a UUID");

    /// <summary>A path date. 400 <c>date must be YYYY-MM-DD</c> otherwise, the web's own text.</summary>
    public static DateOnly Date(string raw)
        => TryDate(raw, out var date) ? date : throw ApiException.BadRequest("date must be YYYY-MM-DD");

    public static bool TryDate(string? raw, out DateOnly date)
        => DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>An integer query parameter with a default and inclusive bounds. 422 when it is
    /// not an integer or is out of range.</summary>
    public static int Int(HttpRequest request, string name, int defaultValue, int min, int max = int.MaxValue)
    {
        var value = OptionalInt(request, name) ?? defaultValue;
        if (value < min)
        {
            throw ApiException.Validation($"{name} must be greater than or equal to {min}");
        }

        if (value > max)
        {
            throw ApiException.Validation($"{name} must be less than or equal to {max}");
        }

        return value;
    }

    /// <summary>An integer query parameter that may be absent. 422 when present and not an
    /// integer.</summary>
    public static int? OptionalInt(HttpRequest request, string name)
    {
        if (!request.Query.TryGetValue(name, out var values) || values.Count == 0)
        {
            return null;
        }

        return int.TryParse(values[^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw ApiException.Validation($"{name} must be an integer");
    }

    /// <summary>A query parameter that must be one of a few exact, case-sensitive values.</summary>
    public static string Choice(HttpRequest request, string name, string defaultValue, params ReadOnlySpan<string> allowed)
    {
        var value = OptionalString(request, name) ?? defaultValue;
        foreach (var candidate in allowed)
        {
            if (string.Equals(candidate, value, StringComparison.Ordinal))
            {
                return value;
            }
        }

        throw ApiException.Validation($"{name} must be one of: {string.Join(", ", allowed.ToArray())}");
    }

    /// <summary>A query parameter that must be present and not empty.</summary>
    public static string RequiredString(HttpRequest request, string name)
        => OptionalString(request, name) is { Length: > 0 } value
            ? value
            : throw ApiException.Validation($"{name} is required");

    public static string? OptionalString(HttpRequest request, string name)
        => request.Query.TryGetValue(name, out var values) && values.Count > 0 ? values[^1] : null;

    /// <summary>The JSON body as <typeparamref name="T"/>. 422 when there is none, it is not JSON
    /// or it does not fit.</summary>
    public static async Task<T> BodyAsync<T>(HttpRequest request, CancellationToken ct)
        where T : class
    {
        if (!request.HasJsonContentType())
        {
            throw ApiException.Validation("A JSON body is required");
        }

        try
        {
            return await request.ReadFromJsonAsync<T>(ApiJson.Options, ct)
                ?? throw ApiException.Validation("A JSON body is required");
        }
        catch (System.Text.Json.JsonException)
        {
            throw ApiException.Validation("The body is not valid JSON for this route");
        }
    }

    /// <summary>200 with the value written through <see cref="ApiJson.Options"/>.</summary>
    public static IResult Json<T>(T value, int statusCode = StatusCodes.Status200OK)
        => Results.Json(value, ApiJson.Options, statusCode: statusCode);
}
