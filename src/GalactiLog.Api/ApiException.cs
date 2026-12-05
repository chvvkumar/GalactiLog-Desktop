namespace GalactiLog.Api;

/// <summary>
/// A refusal with an HTTP status and the text of its <c>{"detail": ...}</c> body. A service
/// throws one for anything the caller did wrong or asked for that is not there; the pipeline
/// writes it as the response, and the MCP endpoint reports it as a failed tool call with the same
/// text. Any other exception is a 500 whose detail says nothing about what went wrong.
/// </summary>
public sealed class ApiException(int statusCode, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;

    public string Detail { get; } = detail;

    /// <summary>400. A value that parsed but cannot be used, such as a date that is not a date.</summary>
    public static ApiException BadRequest(string detail) => new(400, detail);

    /// <summary>403.</summary>
    public static ApiException Forbidden(string detail) => new(403, detail);

    /// <summary>404, with the web's wording by default: <c>Target not found</c>,
    /// <c>Mosaic not found</c>, <c>Thumbnail not found</c>.</summary>
    public static ApiException NotFound(string detail) => new(404, detail);

    /// <summary>409. The request is well formed and cannot be carried out now.</summary>
    public static ApiException Conflict(string detail) => new(409, detail);

    /// <summary>422. A parameter that is missing, malformed or out of range, where the web's
    /// request validation answers 422.</summary>
    public static ApiException Validation(string detail) => new(422, detail);

    /// <summary>501. What a route answers until its service is written.</summary>
    public static ApiException NotImplemented() => new(501, "Not implemented");
}
