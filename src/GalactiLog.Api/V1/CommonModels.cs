namespace GalactiLog.Api.V1;

// The records in this folder are the web application's public /api/v1 models
// (backend/app/schemas/v1.py), one for one. Each is named for its web model with a V1 prefix,
// which keeps them apart from the entities and query models in GalactiLog.Data that an
// implementation has in scope beside them.
//
// The JSON name of a property is its snake_case form (ApiJson). A property is `required` where
// the web model has no default and nullable where the web's is optional; the desktop answers null
// for a field it has no data for.

/// <summary>Equatorial coordinates in degrees, J2000.</summary>
public sealed record V1Position
{
    public double? Ra { get; init; }
    public double? Dec { get; init; }
}

/// <summary>The error envelope: every refusal and every failure is <c>{"detail": "..."}</c>.</summary>
public sealed record V1Error(string Detail);

/// <summary>The web's generic single-field answer, <c>{"status": "ok"}</c>.</summary>
public sealed record V1Status(string Status)
{
    public static V1Status Ok { get; } = new("ok");
}
