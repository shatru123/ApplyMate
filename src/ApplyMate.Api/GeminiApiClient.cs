using System.Text;
using System.Text.Json;

namespace ApplyMate.Api;

/// <summary>
/// Small server-side client for Google's native Gemini Developer API.
/// The API key is sent in the x-goog-api-key header and is never placed in a URL.
/// </summary>
public sealed class GeminiApiClient(HttpClient http, IConfiguration configuration)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(configuration["Gemini:ApiKey"]) ||
        !string.IsNullOrWhiteSpace(configuration["GEMINI_API_KEY"]);

    public async Task<string> GenerateTextAsync(
        string prompt,
        string? systemInstruction,
        bool jsonMode,
        CancellationToken cancellationToken)
    {
        var apiKey = configuration["Gemini:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            apiKey = configuration["GEMINI_API_KEY"];
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("Gemini API key is not configured. Set GEMINI_API_KEY.");

        var model = configuration["Gemini:Model"];
        if (string.IsNullOrWhiteSpace(model))
            model = "gemini-3.8-flash";

        var baseUrl = configuration["Gemini:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            baseUrl = "https://generativelanguage.googleapis.com/v1beta";

        var generationConfig = jsonMode
            ? (object)new { temperature = 0.1, responseMimeType = "application/json", maxOutputTokens = 4096 }
            : new { temperature = 0.4, maxOutputTokens = 2048 };

        var payload = new Dictionary<string, object?>
        {
            ["contents"] = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = prompt } }
                }
            },
            ["generationConfig"] = generationConfig
        };

        if (!string.IsNullOrWhiteSpace(systemInstruction))
        {
            payload["systemInstruction"] = new
            {
                parts = new[] { new { text = systemInstruction } }
            };
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{baseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:generateContent");
        request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Gemini API request failed with HTTP {(int)response.StatusCode}.",
                null,
                response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!document.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0)
            throw new InvalidOperationException("Gemini returned no content candidates.");

        var candidate = candidates[0];
        if (!candidate.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Gemini returned an unexpected response shape.");

        var generated = parts.EnumerateArray()
            .Where(part => part.TryGetProperty("text", out _))
            .Select(part => part.GetProperty("text").GetString())
            .Where(value => !string.IsNullOrWhiteSpace(value));

        var result = string.Join(Environment.NewLine, generated).Trim();
        if (string.IsNullOrWhiteSpace(result))
            throw new InvalidOperationException("Gemini returned an empty text response.");

        return result;
    }
}
