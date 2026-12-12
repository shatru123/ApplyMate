using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApplyMate.Api.Tests;

public sealed class ApplyMateApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName;
    private readonly Dictionary<string, string?> _configOverrides;
    private readonly HttpMessageHandler? _geminiHandler;
    private readonly HttpMessageHandler? _jobsHandler;

    public ApplyMateApiFactory()
        : this(null, null, null)
    {
    }

    internal ApplyMateApiFactory(
        Dictionary<string, string?>? configOverrides = null,
        HttpMessageHandler? geminiHandler = null,
        HttpMessageHandler? jobsHandler = null)
    {
        _databaseName = $"ApplyMateTests_{Guid.NewGuid():N}";
        _configOverrides = configOverrides ?? [];
        _geminiHandler = geminiHandler;
        _jobsHandler = jobsHandler;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>(_configOverrides)
            {
                ["Testing:DatabaseName"] = _databaseName
            };
            config.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            if (_geminiHandler is not null)
            {
                services.AddHttpClient<GeminiApiClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => _geminiHandler);
            }

            if (_jobsHandler is not null)
            {
                services.AddHttpClient("jobs")
                    .ConfigurePrimaryHttpMessageHandler(() => _jobsHandler);
            }
        });
    }
}

public sealed class DelegatingStubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];
    public List<string?> RequestBodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (request.Content is not null)
            RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        else
            RequestBodies.Add(null);

        return await responder(request, cancellationToken);
    }
}
