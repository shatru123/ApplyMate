using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ApplyMate.Api;

public interface IEmailSender
{
    bool IsConfigured { get; }

    Task SendAsync(
        string recipient,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken);
}

public sealed class ResendEmailSender(
    HttpClient httpClient,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<ResendEmailSender> logger) : IEmailSender
{
    private string? ApiKey => configuration["Email:ResendApiKey"]?.Trim();
    private string? FromAddress => configuration["Email:FromAddress"]?.Trim();
    private string? PublicBaseUrl => configuration["Email:PublicBaseUrl"]?.Trim();

    public bool IsConfigured
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ApiKey) ||
                string.IsNullOrWhiteSpace(FromAddress) ||
                !Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out var publicUri))
                return false;

            var isHttps = publicUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            var isHttp = publicUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
            return environment.IsProduction() ? isHttps : isHttps || isHttp;
        }
    }

    public async Task SendAsync(
        string recipient,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new EmailDeliveryNotConfiguredException();

        var fromName = configuration["Email:FromName"]?.Trim();
        var from = string.IsNullOrWhiteSpace(fromName)
            ? FromAddress!
            : $"{fromName} <{FromAddress}>";

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
        request.Content = JsonContent.Create(new
        {
            from,
            to = new[] { recipient },
            subject,
            html = htmlBody,
            text = textBody
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning(
                "Email provider rejected a transactional message. StatusCode={StatusCode}",
                (int)response.StatusCode);
            throw new EmailDeliveryException("The email provider could not accept the message.");
        }
    }
}

public sealed class EmailDeliveryNotConfiguredException : Exception
{
    public EmailDeliveryNotConfiguredException()
        : base("Transactional email delivery is not configured.")
    {
    }
}

public sealed class EmailDeliveryException(string message) : Exception(message);
