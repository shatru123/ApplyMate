using System.Net;
using System.Text;
using System.Text.Json;
using ApplyMate.Api;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class GeminiApiClientTests
{
    [Fact]
    public async Task Uses_interactions_endpoint_headers_and_structured_response_format()
    {
        var responseBody = JsonSerializer.Serialize(new
        {
            id = "int_test_001",
            model = "gemini-4-hydrogen",
            status = "completed",
            steps = new object[]
            {
                new
                {
                    type = "thought",
                    signature = "sig_1"
                },
                new
                {
                    type = "model_output",
                    content = new[]
                    {
                        new { type = "text", text = """{"fullName":"Test Candidate"}""" }
                    }
                }
            },
            usage = new
            {
                total_input_tokens = 120,
                total_output_tokens = 25,
                total_thought_tokens = 15,
                total_cached_tokens = 0,
                total_tokens = 160
            }
        });

        var handler = new StubHandler(_ => OkJson(responseBody));
        using var http = new HttpClient(handler);
        var configuration = BuildConfig(new Dictionary<string, string?>
        {
            ["Gemini:ApiKey"] = "test-gemini-key",
            ["Gemini:Model"] = "gemini-4-hydrogen",
            ["Gemini:BaseUrl"] = "https://generativelanguage.googleapis.com/v1"
        });
        var client = new GeminiApiClient(http, configuration);

        var result = await client.CreateInteractionAsync(
            new GeminiInteractionRequest(
                Workflow: "ResumeExtraction",
                Prompt: "Parse this resume.",
                SystemInstruction: "Return JSON only.",
                JsonOutput: true,
                JsonSchema: AiPromptsAndSchemas.ResumeExtractionSchema,
                ThinkingLevel: "low",
                MaxOutputTokens: 32768),
            CancellationToken.None);

        Assert.Equal("""{"fullName":"Test Candidate"}""", result.Text);
        Assert.Equal("int_test_001", result.InteractionId);
        Assert.Equal("gemini-4-hydrogen", result.Model);
        Assert.Equal(160, result.Usage.TotalTokens);
        Assert.Equal(120, result.Usage.InputTokens);
        Assert.Equal(25, result.Usage.OutputTokens);
        Assert.Equal(15, result.Usage.ThoughtTokens);

        Assert.Equal("test-gemini-key", handler.LastApiKey);
        Assert.Equal(GeminiOptions.DefaultApiRevision, handler.LastApiRevision);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1/interactions",
            handler.LastRequestUri?.ToString());

        using var request = JsonDocument.Parse(handler.LastRequestBody!);
        var root = request.RootElement;
        Assert.Equal("gemini-4-hydrogen", root.GetProperty("model").GetString());
        Assert.Equal("Return JSON only.", root.GetProperty("system_instruction").GetString());
        Assert.False(root.GetProperty("store").GetBoolean());

        var responseFormat = root.GetProperty("response_format");
        Assert.Equal("text", responseFormat.GetProperty("type").GetString());
        Assert.Equal("application/json", responseFormat.GetProperty("mime_type").GetString());
        Assert.Equal("object", responseFormat.GetProperty("schema").GetProperty("type").GetString());

        var genConfig = root.GetProperty("generation_config");
        Assert.Equal("low", genConfig.GetProperty("thinking_level").GetString());
        Assert.Equal(32768, genConfig.GetProperty("max_output_tokens").GetInt32());

        // Gemini 4 / 3.6+ deprecated sampling params must NOT be sent
        Assert.False(genConfig.TryGetProperty("temperature", out _));
        Assert.False(genConfig.TryGetProperty("top_p", out _));
        Assert.False(genConfig.TryGetProperty("top_k", out _));
    }

    [Fact]
    public async Task Requires_a_gemini_api_key_before_sending_request()
    {
        var handler = new StubHandler(_ => OkJson("""{"steps":[]}"""));
        using var http = new HttpClient(handler);
        var client = new GeminiApiClient(http, new ConfigurationBuilder().Build());

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() =>
            client.GenerateTextAsync("Hello", null, false, CancellationToken.None));

        Assert.Equal(GeminiErrorCategory.NotConfigured, ex.Category);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Does_not_retry_authentication_or_model_not_found_errors()
    {
        var authHandler = new StubHandler(_ => ErrorJson(HttpStatusCode.Unauthorized, """{"error":"invalid api key"}"""));
        using var authHttp = new HttpClient(authHandler);
        var authClient = new GeminiApiClient(authHttp, BuildConfig());

        var authEx = await Assert.ThrowsAsync<GeminiApiException>(() =>
            authClient.GenerateTextAsync("Hello", null, false, CancellationToken.None));
        Assert.Equal(GeminiErrorCategory.AuthenticationFailed, authEx.Category);
        Assert.Equal(1, authHandler.CallCount);

        var modelHandler = new StubHandler(_ => ErrorJson(HttpStatusCode.NotFound, """{"error":"model not found"}"""));
        using var modelHttp = new HttpClient(modelHandler);
        var modelClient = new GeminiApiClient(modelHttp, BuildConfig());

        var modelEx = await Assert.ThrowsAsync<GeminiApiException>(() =>
            modelClient.GenerateTextAsync("Hello", null, false, CancellationToken.None));
        Assert.Equal(GeminiErrorCategory.ModelUnavailable, modelEx.Category);
        Assert.Equal(1, modelHandler.CallCount);
    }

    [Fact]
    public async Task Retries_transient_rate_limit_and_succeeds()
    {
        var handler = new StubHandler(attempt =>
        {
            if (attempt == 1)
                return ErrorJson((HttpStatusCode)429, """{"error":"rate limit"}""");

            return OkJson(JsonSerializer.Serialize(new
            {
                id = "int_retry_ok",
                status = "completed",
                steps = new[]
                {
                    new
                    {
                        type = "model_output",
                        content = new[] { new { type = "text", text = "Recovered response" } }
                    }
                }
            }));
        });

        using var http = new HttpClient(handler);
        var client = new GeminiApiClient(http, BuildConfig());

        var result = await client.GenerateTextAsync("Hello", null, false, CancellationToken.None);
        Assert.Equal("Recovered response", result);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Rejects_malformed_or_failed_interaction_responses()
    {
        var malformedHandler = new StubHandler(_ => OkJson("{not-json"));
        using var malformedHttp = new HttpClient(malformedHandler);
        var malformedClient = new GeminiApiClient(malformedHttp, BuildConfig());

        var malformedEx = await Assert.ThrowsAsync<GeminiApiException>(() =>
            malformedClient.GenerateTextAsync("Hello", null, false, CancellationToken.None));
        Assert.Equal(GeminiErrorCategory.InvalidResponse, malformedEx.Category);

        var failedHandler = new StubHandler(_ => OkJson("""{"id":"int_fail","status":"failed","errors":[{"message":"Safety filter triggered"}]}"""));
        using var failedHttp = new HttpClient(failedHandler);
        var failedClient = new GeminiApiClient(failedHttp, BuildConfig());

        var failedEx = await Assert.ThrowsAsync<GeminiApiException>(() =>
            failedClient.GenerateTextAsync("Hello", null, false, CancellationToken.None));
        Assert.Equal(GeminiErrorCategory.UpstreamError, failedEx.Category);
        Assert.Contains("Safety filter triggered", failedEx.SafeMessage);
    }

    [Fact]
    public async Task Rejects_incomplete_in_progress_and_missing_interaction_statuses()
    {
        foreach (var status in new[] { "incomplete", "in_progress" })
        {
            var partialHandler = new StubHandler(_ => OkJson(JsonSerializer.Serialize(new
            {
                id = "int_partial",
                status,
                steps = new[]
                {
                    new { type = "model_output", content = new[] { new { type = "text", text = "{\\\"partial\\\":true" } } }
                }
            })));
            using var partialHttp = new HttpClient(partialHandler);
            var partialClient = new GeminiApiClient(partialHttp, BuildConfig());

            var ex = await Assert.ThrowsAsync<GeminiApiException>(() =>
                partialClient.GenerateTextAsync("Return JSON", null, true, CancellationToken.None));
            Assert.Equal(GeminiErrorCategory.UpstreamError, ex.Category);
            Assert.Contains(status, ex.SafeMessage, StringComparison.OrdinalIgnoreCase);
        }

        var missingStatusHandler = new StubHandler(_ => OkJson(
            """{"steps":[{"type":"model_output","content":[{"type":"text","text":"partial output"}]}]}"""));
        using var missingStatusHttp = new HttpClient(missingStatusHandler);
        var missingStatusClient = new GeminiApiClient(missingStatusHttp, BuildConfig());

        var missingStatusEx = await Assert.ThrowsAsync<GeminiApiException>(() =>
            missingStatusClient.GenerateTextAsync("Hello", null, false, CancellationToken.None));
        Assert.Equal(GeminiErrorCategory.InvalidResponse, missingStatusEx.Category);
    }

    [Fact]
    public void Health_snapshot_never_exposes_api_key()
    {
        var handler = new StubHandler(_ => OkJson("{}"));
        using var http = new HttpClient(handler);
        var client = new GeminiApiClient(http, BuildConfig(new Dictionary<string, string?>
        {
            ["Gemini:ApiKey"] = "super-secret-gemini-key-12345",
            ["Gemini:Model"] = "gemini-4-hydrogen"
        }));

        var json = JsonSerializer.Serialize(client.GetHealthConfigurationSnapshot());
        Assert.DoesNotContain("super-secret-gemini-key-12345", json);
        Assert.Contains("Interactions API", json);
        Assert.Contains("gemini-4-hydrogen", json);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?>? overrides = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(overrides ?? new Dictionary<string, string?>
            {
                ["Gemini:ApiKey"] = "test-gemini-key",
                ["Gemini:Model"] = "gemini-4-hydrogen"
            })
            .Build();

    private static HttpResponseMessage OkJson(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage ErrorJson(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public string? LastApiKey { get; private set; }
        public string? LastApiRevision { get; private set; }
        public Uri? LastRequestUri { get; private set; }
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequestUri = request.RequestUri;
            LastApiKey = request.Headers.TryGetValues("x-goog-api-key", out var values) ? values.Single() : null;
            LastApiRevision = request.Headers.TryGetValues("Api-Revision", out var rev) ? rev.Single() : null;
            LastRequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return responder(CallCount);
        }
    }
}
