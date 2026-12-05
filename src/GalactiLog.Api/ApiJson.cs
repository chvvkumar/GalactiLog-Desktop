using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace GalactiLog.Api;

/// <summary>
/// The one <see cref="JsonSerializerOptions"/> every body of the local API is written and read
/// with: the REST responses, the request bodies and the MCP tool results.
/// </summary>
/// <remarks>
/// The field names are the web application's <c>/api/v1</c> names. They come from the snake_case
/// policy over the property names of the records in <c>GalactiLog.Api.V1</c>, not from a
/// per-property attribute, and <c>V1ContractTests</c> pins every record's name set against the
/// web's schema, so a property renamed here fails there.
/// <para>
/// A null is written as <c>null</c>, never omitted: the web's models emit every field, and a
/// client written against it reads a missing key as a different thing from a null one. Dictionary
/// keys (filter names, equipment roles) are data and pass through untouched.
/// </para>
/// <para>
/// A <see cref="double"/> that is NaN or infinite makes the serializer throw, which the pipeline
/// answers with a 500. A service must map such a value to null before it returns it.
/// </para>
/// </remarks>
public static class ApiJson
{
    /// <summary>The shared, read-only options.</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    /// <summary>Applies the API's conventions to another options instance, which is how the
    /// server's own minimal API JSON options are made to agree with <see cref="Options"/>.</summary>
    public static void Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        options.DictionaryKeyPolicy = null;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        options.PropertyNameCaseInsensitive = false;
        options.NumberHandling = JsonNumberHandling.Strict;

        // Names such as "Sh2-155", "M 31 (Andromeda's core)" and "Hα" go out as written rather
        // than as \u escapes. The responses are application/json, never embedded in HTML.
        options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    }

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        Configure(options);
        options.MakeReadOnly();
        return options;
    }
}
