using System.Net;
using System.Text.Json;
using ApplyMate.Api;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class GeminiApiClientTests
{
    [Fact]
    public async Task Uses_native_gemini_endpoint_and_api_key_header()
    {
        var responseBody = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { text = """{"fullName":"Test Candidate"}""" }
                        }
                    }
                }
            }
        });
        var handler = new StubHandler(responseBody);
        using var http = new HttpClient(handler);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gemini:ApiKey"] = "test-gemini-key",
                ["Gemini:Model"] = "gemini-3.8-flash",
                ["Gemini:BaseUrl"] = "https://generativelanguage.googleapis.com/v1beta"
            })
            .Build();
        var client = new GeminiApiClient(http, configuration);

        var generated = await client.GenerateTextAsync(
            "Parse this resume.", "Return JSON only.", true, CancellationToken.None);

        Assert.Equal("""{"fullName":"Test Candidate"}""", generated);
        Assert.Equal("test-gemini-key", handler.ApiKey);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent",
            handler.RequestUri?.ToString());
        using var request = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("application/json", request.RootElement
            .GetProperty("generationConfig").GetProperty("responseMimeType").GetString());
        Assert.Equal("Return JSON only.", request.RootElement
            .GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Requires_a_gemini_api_key_before_sending_request()
    {
        var handler = new StubHandler("""{"candidates":[]}""");
        using var http = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().Build();
        var client = new GeminiApiClient(http, configuration);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GenerateTextAsync("Hello", null, false, CancellationToken.None));
        Assert.Null(handler.RequestUri);
    }

    private sealed class StubHandler(string responseBody) : HttpMessageHandler
    {
        public string? ApiKey { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            ApiKey = request.Headers.TryGetValues("x-goog-api-key", out var values)
                ? values.Single()
                : null;
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody)
            };
        }
    }
}
