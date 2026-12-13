using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace ApplyMate.Api;

/// <summary>
/// Server-side client for Google's Gemini Interactions API (POST /v1/interactions or /v1beta/interactions).
/// Sends the API key strictly in the x-goog-api-key header; never logs keys or sensitive prompt text.
/// </summary>
public sealed class GeminiApiClient(
    HttpClient http,
    IConfiguration configuration,
    ILogger<GeminiApiClient>? logger = null)
{
    private const int MaxPromptCharacters = 60_000;
    private const int MaxRetries = 2;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(GeminiOptions.ResolveApiKey(configuration));

    public string ConfiguredModel => GeminiOptions.ResolveModel(configuration);

    public string ConfiguredBaseUrl => GeminiOptions.ResolveBaseUrl(configuration);

    public object GetHealthConfigurationSnapshot()
    {
        var model = ConfiguredModel;
        var isDeprecated = GeminiOptions.DeprecatedModels.Contains(model);
        var isKnownCurrent = GeminiOptions.KnownCurrentModels.Contains(model, StringComparer.OrdinalIgnoreCase);

        return new
        {
            configured = IsConfigured,
            provider = "Google Gemini",
            apiInterface = "Interactions API",
            endpoint = $"{ConfiguredBaseUrl}/interactions",
            model,
            modelCompatibility = isDeprecated
                ? "Deprecated model identifier; switch GEMINI_MODEL to gemini-4-hydrogen."
                : isKnownCurrent
                    ? "Supported current model"
                    : "Custom model identifier",
            storeInteractions = GeminiOptions.ResolveStoreInteractions(configuration)
        };
    }

    public async Task<string> GenerateTextAsync(
        string prompt,
        string? systemInstruction,
        bool jsonMode,
        CancellationToken cancellationToken)
    {
        var result = await CreateInteractionAsync(
            new GeminiInteractionRequest(
                Workflow: "General",
                Prompt: prompt,
                SystemInstruction: systemInstruction,
                JsonOutput: jsonMode,
                ThinkingLevel: jsonMode ? "low" : "medium",
                MaxOutputTokens: 32768),
            cancellationToken);
        return result.Text;
    }

    public async Task<GeminiInteractionResult> CreateInteractionAsync(
        GeminiInteractionRequest requestSpec,
        CancellationToken cancellationToken)
    {
        var apiKey = GeminiOptions.ResolveApiKey(configuration)
            ?? throw new GeminiApiException(
                GeminiErrorCategory.NotConfigured,
                "Gemini API key is not configured. Set GEMINI_API_KEY on the server.");

        if (string.IsNullOrWhiteSpace(requestSpec.Prompt))
            throw new GeminiApiException(GeminiErrorCategory.InvalidRequest, "Prompt input must not be empty.");

        var boundedPrompt = requestSpec.Prompt.Length > MaxPromptCharacters
            ? requestSpec.Prompt[..MaxPromptCharacters]
            : requestSpec.Prompt;

        var model = ConfiguredModel;
        var baseUrl = ConfiguredBaseUrl;
        var endpoint = $"{baseUrl}/interactions";
        var store = GeminiOptions.ResolveStoreInteractions(configuration);

        var payload = BuildRequestPayload(model, boundedPrompt, requestSpec, store);
        var payloadJson = JsonSerializer.Serialize(payload);

        var stopwatch = Stopwatch.StartNew();

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint);
            httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
            httpRequest.Headers.TryAddWithoutValidation("Api-Revision", GeminiOptions.DefaultApiRevision);
            httpRequest.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            HttpResponseMessage? response = null;
            try
            {
                response = await http.SendAsync(httpRequest, HttpCompletionOption.ResponseContentRead, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    var ex = ClassifyHttpFailure((int)response.StatusCode, body, model);
                    if (ShouldRetry(ex.Category) && attempt < MaxRetries)
                    {
                        var delay = ComputeBackoffDelay(response, attempt);
                        logger?.LogWarning(
                            "Gemini transient error {Category} ({StatusCode}) for workflow {Workflow}; retrying in {DelayMs}ms (attempt {Attempt}/{MaxRetries}).",
                            ex.Category, (int)response.StatusCode, requestSpec.Workflow, delay.TotalMilliseconds, attempt + 1, MaxRetries);
                        response.Dispose();
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }

                    throw ex;
                }

                stopwatch.Stop();
                var parsed = ParseInteractionResponse(body, model, stopwatch.ElapsedMilliseconds);
                logger?.LogInformation(
                    "Gemini interaction succeeded. Workflow={Workflow} Model={Model} LatencyMs={LatencyMs} TotalTokens={TotalTokens}",
                    requestSpec.Workflow, parsed.Model, parsed.LatencyMs, parsed.Usage.TotalTokens);
                return parsed;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                response?.Dispose();
                throw;
            }
            catch (TaskCanceledException tex) when (!cancellationToken.IsCancellationRequested)
            {
                response?.Dispose();
                throw new GeminiApiException(
                    GeminiErrorCategory.Timeout,
                    "Gemini request timed out before completing.",
                    innerException: tex);
            }
            catch (HttpRequestException hex)
            {
                response?.Dispose();
                if (attempt < MaxRetries)
                {
                    var delay = TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt));
                    logger?.LogWarning(
                        "Gemini network error for workflow {Workflow}; retrying in {DelayMs}ms (attempt {Attempt}/{MaxRetries}).",
                        requestSpec.Workflow, delay.TotalMilliseconds, attempt + 1, MaxRetries);
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }

                throw new GeminiApiException(
                    GeminiErrorCategory.UpstreamError,
                    "Network failure while contacting the Gemini API.",
                    innerException: hex);
            }
            finally
            {
                response?.Dispose();
            }
        }

        throw new GeminiApiException(GeminiErrorCategory.UpstreamError, "Gemini request exhausted retries.");
    }

    private static Dictionary<string, object?> BuildRequestPayload(
        string model,
        string prompt,
        GeminiInteractionRequest requestSpec,
        bool store)
    {
        var clampedMaxOutputTokens = Math.Clamp(requestSpec.MaxOutputTokens, 512, 65536);
        var thinkingLevel = string.IsNullOrWhiteSpace(requestSpec.ThinkingLevel) ? "low" : requestSpec.ThinkingLevel;

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["input"] = prompt,
            ["store"] = store,
            ["generation_config"] = new Dictionary<string, object?>
            {
                ["thinking_level"] = thinkingLevel,
                ["max_output_tokens"] = clampedMaxOutputTokens
            }
        };

        if (!string.IsNullOrWhiteSpace(requestSpec.SystemInstruction))
            payload["system_instruction"] = requestSpec.SystemInstruction;

        if (requestSpec.JsonOutput || requestSpec.JsonSchema is not null)
        {
            var responseFormat = new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["mime_type"] = "application/json"
            };
            if (requestSpec.JsonSchema is not null)
                responseFormat["schema"] = requestSpec.JsonSchema;
            payload["response_format"] = responseFormat;
        }

        return payload;
    }

    private static GeminiInteractionResult ParseInteractionResponse(string rawJson, string fallbackModel, long latencyMs)
    {
        using var document = ParseJsonSafe(rawJson);
        var root = document.RootElement;

        if (!root.TryGetProperty("status", out var statusProp) || statusProp.ValueKind != JsonValueKind.String)
            throw new GeminiApiException(GeminiErrorCategory.InvalidResponse,
                "Gemini response did not include a valid interaction status.");

        var status = statusProp.GetString();
        if (!string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            var errMsg = ExtractInteractionErrorMessage(root)
                ?? $"Gemini interaction did not complete (status '{status}').";
            throw new GeminiApiException(GeminiErrorCategory.UpstreamError, errMsg);
        }

        var interactionId = root.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
            ? idProp.GetString()
            : null;
        var model = root.TryGetProperty("model", out var modelProp) && modelProp.ValueKind == JsonValueKind.String
            ? modelProp.GetString() ?? fallbackModel
            : fallbackModel;

        var text = ExtractOutputText(root);
        if (string.IsNullOrWhiteSpace(text))
            throw new GeminiApiException(GeminiErrorCategory.InvalidResponse, "Gemini returned an empty model output.");

        var usage = ExtractUsage(root);
        return new GeminiInteractionResult(text, interactionId, model, usage, latencyMs);
    }

    private static JsonDocument ParseJsonSafe(string rawJson)
    {
        try
        {
            return JsonDocument.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            throw new GeminiApiException(
                GeminiErrorCategory.InvalidResponse,
                "Gemini returned malformed JSON.",
                innerException: ex);
        }
    }

    private static string ExtractOutputText(JsonElement root)
    {
        // Primary Interactions API structure: steps[] -> { type: "model_output", content: [{ type: "text", text: "..." }] }
        if (root.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array)
        {
            var segments = new List<string>();
            foreach (var step in steps.EnumerateArray())
            {
                var stepType = step.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (!string.Equals(stepType, "model_output", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!step.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var block in content.EnumerateArray())
                {
                    var blockType = block.TryGetProperty("type", out var bt) ? bt.GetString() : "text";
                    if (string.Equals(blockType, "text", StringComparison.OrdinalIgnoreCase) &&
                        block.TryGetProperty("text", out var textEl) &&
                        textEl.ValueKind == JsonValueKind.String)
                    {
                        var val = textEl.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            segments.Add(val);
                    }
                }
            }

            if (segments.Count > 0)
                return string.Join(Environment.NewLine, segments).Trim();
        }

        // Secondary fallback if an endpoint/proxy returns legacy candidates[] shape
        if (root.TryGetProperty("candidates", out var candidates) &&
            candidates.ValueKind == JsonValueKind.Array &&
            candidates.GetArrayLength() > 0)
        {
            var candidate = candidates[0];
            if (candidate.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts) &&
                parts.ValueKind == JsonValueKind.Array)
            {
                var texts = parts.EnumerateArray()
                    .Where(p => p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                    .Select(p => p.GetProperty("text").GetString())
                    .Where(v => !string.IsNullOrWhiteSpace(v));
                var joined = string.Join(Environment.NewLine, texts).Trim();
                if (!string.IsNullOrWhiteSpace(joined))
                    return joined;
            }
        }

        return "";
    }

    private static GeminiTokenUsage ExtractUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
            return new GeminiTokenUsage(null, null, null, null, null);

        static int? ReadInt(JsonElement el, string name) =>
            el.TryGetProperty(name, out var prop) && prop.TryGetInt32(out var val) ? val : null;

        return new GeminiTokenUsage(
            ReadInt(usage, "total_input_tokens"),
            ReadInt(usage, "total_output_tokens"),
            ReadInt(usage, "total_thought_tokens"),
            ReadInt(usage, "total_cached_tokens"),
            ReadInt(usage, "total_tokens"));
    }

    private static string? ExtractInteractionErrorMessage(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Array || errors.GetArrayLength() == 0)
            return null;

        var first = errors[0];
        return first.TryGetProperty("message", out var msg) ? msg.GetString() : null;
    }

    private static GeminiApiException ClassifyHttpFailure(int statusCode, string responseBody, string model)
    {
        var lower = responseBody.ToLowerInvariant();
        if (statusCode is 401 or 403)
        {
            return new GeminiApiException(
                GeminiErrorCategory.AuthenticationFailed,
                "Gemini API authentication failed. Verify GEMINI_API_KEY and API permissions.",
                statusCode);
        }

        if (statusCode == 404 || lower.Contains("model") && lower.Contains("not found"))
        {
            return new GeminiApiException(
                GeminiErrorCategory.ModelUnavailable,
                $"Configured Gemini model '{model}' was unavailable or not found.",
                statusCode);
        }

        if (statusCode == 429)
        {
            var isQuota = lower.Contains("quota") || lower.Contains("exceeded your current quota") || lower.Contains("billing");
            return new GeminiApiException(
                isQuota ? GeminiErrorCategory.QuotaExceeded : GeminiErrorCategory.RateLimited,
                isQuota
                    ? "Gemini API quota exceeded. Check billing or usage limits in Google AI Studio."
                    : "Gemini API rate limit reached. Please retry shortly.",
                statusCode);
        }

        if (statusCode == 400)
        {
            return new GeminiApiException(
                GeminiErrorCategory.InvalidRequest,
                "Gemini rejected the request arguments or schema configuration.",
                statusCode);
        }

        return new GeminiApiException(
            GeminiErrorCategory.UpstreamError,
            $"Gemini API returned HTTP {statusCode}.",
            statusCode);
    }

    private static bool ShouldRetry(GeminiErrorCategory category) =>
        category is GeminiErrorCategory.RateLimited or GeminiErrorCategory.UpstreamError;

    private static TimeSpan ComputeBackoffDelay(HttpResponseMessage response, int attempt)
    {
        const double maxRetryAfterSeconds = 30;

        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
            return TimeSpan.FromSeconds(Math.Min(delta.TotalSeconds, maxRetryAfterSeconds));

        if (response.Headers.RetryAfter?.Date is { } retryDate)
        {
            var dateDelay = retryDate - DateTimeOffset.UtcNow;
            if (dateDelay > TimeSpan.Zero)
                return TimeSpan.FromSeconds(Math.Min(dateDelay.TotalSeconds, maxRetryAfterSeconds));
        }

        var jitterMs = Random.Shared.Next(50, 200);
        return TimeSpan.FromMilliseconds((400 * Math.Pow(2, attempt)) + jitterMs);
    }
}
