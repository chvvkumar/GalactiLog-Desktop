namespace GalactiLog.Api.Services.Library;

// The serializer throws on a double that is NaN or infinite (ApiJson), which the pipeline would
// answer with a 500 for the whole response. Every double a library answer carries goes through
// one of these two on its way out: a nullable field reads null, a required one reads zero.
internal static class Finite
{
    public static double? OrNull(double? value)
        => value is { } number && double.IsFinite(number) ? number : null;

    public static double OrZero(double value)
        => double.IsFinite(value) ? value : 0;
}
