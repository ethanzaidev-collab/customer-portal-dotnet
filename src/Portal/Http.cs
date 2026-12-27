using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CustomerPortal;

/// <summary>What the browser gets when something does not work out. The text is shown as it is.</summary>
public sealed record Problem(string Code, string Message, string? Field = null)
{
    public static IResult NotFound(string message) => Results.Json(new Problem("not_found", message), statusCode: 404);
    public static IResult Invalid(string field, string message) => Results.Json(new Problem("invalid", message, field), statusCode: 422);
    public static IResult Is(int status, string code, string message) => Results.Json(new Problem(code, message), statusCode: status);
}

public static class Json
{
    public static void Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new DecimalAsText());
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    }

    /// <summary>JavaScript has no decimal type. As text, an amount arrives with every digit it had.</summary>
    private sealed class DecimalAsText : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new JsonException("The browser never sends amounts");

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("0.###", CultureInfo.InvariantCulture));
    }
}

/// <summary>Headers for every answer, and the check that a change really comes from the portal's own page.</summary>
public sealed class Protection(RequestDelegate next)
{
    public const string OwnHeader = "X-Portal";

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";

        if (context.Request.Path.StartsWithSegments("/api"))
        {
            headers.CacheControl = "no-store";
            bool changes = !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method);

            // Another site can make a browser send the cookie, but not this header: that needs a CORS permission nobody gives.
            if (changes && context.Request.Headers[OwnHeader] != "1")
            {
                return Problem.Is(400, "foreign_request", "This request did not come from the portal").ExecuteAsync(context);
            }
        }

        return next(context);
    }
}

public static class Query
{
    /// <summary>Reads a filter from the address the way the JSON writes it, "inProgress" and not "InProgress". Numbers are refused.</summary>
    public static bool TryRead<T>(string? text, T fallback, out T value)
    {
        value = fallback;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        string? name = Enum.GetNames(type).FirstOrDefault(n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (name is null)
        {
            return false;
        }

        value = (T)Enum.Parse(type, name);
        return true;
    }
}

public static class HttpRequestExtensions
{
    /// <summary>The key the browser made up for one press of a button. The same key means the same press.</summary>
    public static bool TryGetSendKey(this HttpRequest request, out Guid key) => Guid.TryParse(request.Headers["Idempotency-Key"], out key);

    public static readonly IResult NoSendKey = Problem.Is(400, "no_key", "The Idempotency-Key header must be a UUID");
}
