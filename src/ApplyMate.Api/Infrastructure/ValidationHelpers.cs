using System.Net;
using System.Net.Mail;
using System.Text.Json;

namespace ApplyMate.Api;

public static class ValidationHelpers
{
    public static bool IsValidOptionalEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return true;
        var trimmed = email.Trim();
        if (trimmed.Length > 254) return false;
        return MailAddress.TryCreate(trimmed, out var parsed) &&
               parsed.Address.Equals(trimmed, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSafeHttpUrl(string? url, bool allowLocalhost = true)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        if (url.Length > 2048) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;

        if (IPAddress.TryParse(uri.Host, out var ip))
        {
            var bytes = ip.GetAddressBytes();
            // Block link-local / cloud metadata range 169.254.0.0/16
            if (bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254)
                return false;
            if (!allowLocalhost && IPAddress.IsLoopback(ip))
                return false;
        }
        else if (!allowLocalhost && uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool IsJsonArray(string? value, int maxBytes = 250_000)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Length > maxBytes) return false;
        try
        {
            using var doc = JsonDocument.Parse(value);
            return doc.RootElement.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool IsJsonObject(string? value, int maxBytes = 250_000)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Length > maxBytes) return false;
        try
        {
            using var doc = JsonDocument.Parse(value);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string EnsureSafePathInsideRoot(string rootDirectory, string candidatePath)
    {
        var fullRoot = Path.GetFullPath(rootDirectory);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;
        var fullCandidate = Path.GetFullPath(candidatePath);
        if (!fullCandidate.StartsWith(fullRoot, StringComparison.Ordinal))
            throw new InvalidOperationException("Resolved file path escapes the configured storage boundary.");
        return fullCandidate;
    }

    public static List<string> NormalizeStringList(IEnumerable<string>? values, int maxItems = 100, int maxItemLength = 120)
    {
        if (values is null) return [];
        return values
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Where(s => s.Length <= maxItemLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxItems)
            .ToList();
    }

    public static string SanitizeBounded(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    public static string? SanitizeOptionalBounded(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    public static IResult ValidationProblem(HttpContext httpContext, string message, Dictionary<string, string[]>? fieldErrors = null)
    {
        var correlationId = httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? httpContext.TraceIdentifier;
        return Results.BadRequest(new ApiErrorResponse(message, "VALIDATION_ERROR", correlationId, fieldErrors));
    }
}
