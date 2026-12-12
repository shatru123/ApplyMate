using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApplyMate.Api;

public sealed class JobDiscoveryService(IHttpClientFactory clients)
{
    private static readonly string[] KnownSkills =
    [
        "C#", ".NET", "ASP.NET Core", "Microservices", "PostgreSQL", "SQL Server", "RabbitMQ",
        "Docker", "Kubernetes", "Azure", "AWS", "Redis", "React", "TypeScript", "Python",
        "Java", "EF Core", "REST APIs", "gRPC", "Terraform", "OpenTelemetry"
    ];

    public async Task<List<JobPosting>> DiscoverAsync(JobDiscoveryRequest request, CancellationToken ct)
    {
        var results = new List<JobPosting>();
        var client = clients.CreateClient("jobs");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ApplyMateAI/0.1 (personal job discovery)");
        foreach (var board in request.GreenhouseBoards.Where(IsSafeSlug).Distinct().Take(20))
        {
            try
            {
                using var doc = JsonDocument.Parse(await client.GetStringAsync($"https://boards-api.greenhouse.io/v1/boards/{Uri.EscapeDataString(board)}/jobs?content=true", ct));
                foreach (var item in doc.RootElement.GetProperty("jobs").EnumerateArray())
                {
                    var title = GetString(item, "title");
                    var url = GetString(item, "absolute_url");
                    var location = item.TryGetProperty("location", out var loc) ? GetString(loc, "name") : "Not specified";
                    var description = StripHtml(GetString(item, "content"));
                    results.Add(Create("greenhouse", GetString(item, "id"), board, title, location, url, description));
                }
            }
            catch (HttpRequestException) { }
            catch (JsonException) { }
        }

        foreach (var board in request.LeverBoards.Where(IsSafeSlug).Distinct().Take(20))
        {
            try
            {
                using var doc = JsonDocument.Parse(await client.GetStringAsync($"https://api.lever.co/v0/postings/{Uri.EscapeDataString(board)}?mode=json", ct));
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    var categories = item.TryGetProperty("categories", out var c) ? c : default;
                    var location = categories.ValueKind == JsonValueKind.Object ? GetString(categories, "location") : "Not specified";
                    results.Add(Create("lever", GetString(item, "id"), board, GetString(item, "text"), location,
                        GetString(item, "hostedUrl"), GetString(item, "descriptionPlain")));
                }
            }
            catch (HttpRequestException) { }
            catch (JsonException) { }
        }
        return results;
    }

    private static JobPosting Create(string source, string id, string company, string title, string location, string url, string description)
    {
        var text = $"{title} {location} {description}";
        var skills = KnownSkills.Where(s => text.Contains(s, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new JobPosting
        {
            ExternalId = $"{source}:{id}", Source = source, Company = company, Title = title,
            Location = location, Url = url, Description = description[..Math.Min(description.Length, 12000)],
            IsRemote = Regex.IsMatch(text, @"\b(remote|work from home|distributed)\b", RegexOptions.IgnoreCase),
            Skills = skills
        };
    }

    private static string GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString()
            : "";
    private static string StripHtml(string html) => Regex.Replace(System.Net.WebUtility.HtmlDecode(html), "<[^>]+>", " ").Replace("&nbsp;", " ").Trim();
    private static bool IsSafeSlug(string? slug) => !string.IsNullOrWhiteSpace(slug) && Regex.IsMatch(slug, "^[a-zA-Z0-9_-]{1,80}$");
}
