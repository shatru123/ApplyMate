namespace ApplyMate.Api;

public enum GeminiErrorCategory
{
    NotConfigured,
    AuthenticationFailed,
    RateLimited,
    QuotaExceeded,
    ModelUnavailable,
    InvalidRequest,
    Timeout,
    UpstreamError,
    InvalidResponse
}

public sealed class GeminiApiException(
    GeminiErrorCategory category,
    string safeMessage,
    int? httpStatusCode = null,
    Exception? innerException = null) : Exception(safeMessage, innerException)
{
    public GeminiErrorCategory Category { get; } = category;
    public string SafeMessage { get; } = safeMessage;
    public int? HttpStatusCode { get; } = httpStatusCode;
}

public sealed class GeminiOptions
{
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1";
    public const string DefaultModel = "gemini-4-hydrogen";
    public const string DefaultApiRevision = "2026-05-20";

    public static readonly IReadOnlyList<string> KnownCurrentModels =
    [
        "gemini-4-hydrogen",
        "gemini-4-argon",
        "gemini-4-neon",
        "gemini-4-carbon",
        "gemini-3.8-flash",
        "gemini-3.6-flash",
        "gemini-3.5-flash-lite",
        "gemini-flash-latest",
        "gemini-pro-latest"
    ];

    public static readonly IReadOnlySet<string> DeprecatedModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "gemini-1.5-pro", "gemini-1.5-flash", "gemini-2.0-flash", "gemini-2.0-flash-lite",
        "gemini-2.5-pro", "gemini-2.5-flash", "gemini-2.5-flash-lite", "gemini-3.5-flash", "gemini-3.7-flash"
    };

    public static string? ResolveApiKey(IConfiguration configuration)
    {
        var key = configuration["Gemini:ApiKey"];
        if (string.IsNullOrWhiteSpace(key))
            key = configuration["GEMINI_API_KEY"];
        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    public static string ResolveModel(IConfiguration configuration)
    {
        var model = configuration["Gemini:Model"];
        if (string.IsNullOrWhiteSpace(model))
            model = configuration["GEMINI_MODEL"];
        return string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
    }

    public static string ResolveBaseUrl(IConfiguration configuration)
    {
        var baseUrl = configuration["Gemini:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            baseUrl = configuration["GEMINI_BASE_URL"];
        return string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim().TrimEnd('/');
    }

    public static bool ResolveStoreInteractions(IConfiguration configuration)
    {
        var raw = configuration["Gemini:StoreInteractions"];
        return bool.TryParse(raw, out var value) && value;
    }
}

public sealed record GeminiTokenUsage(
    int? InputTokens,
    int? OutputTokens,
    int? ThoughtTokens,
    int? CachedTokens,
    int? TotalTokens);

public sealed record GeminiInteractionRequest(
    string Workflow,
    string Prompt,
    string? SystemInstruction = null,
    bool JsonOutput = false,
    object? JsonSchema = null,
    string ThinkingLevel = "low",
    int MaxOutputTokens = 32768);

public sealed record GeminiInteractionResult(
    string Text,
    string? InteractionId,
    string Model,
    GeminiTokenUsage Usage,
    long LatencyMs);
