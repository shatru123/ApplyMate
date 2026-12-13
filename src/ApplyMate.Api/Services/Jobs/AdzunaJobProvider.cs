using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace ApplyMate.Api;

/// <summary>
/// Searches Adzuna's India job index. Adzuna is an aggregation source; it does not
/// independently verify that every employer or vacancy is genuine.
/// </summary>
public sealed class AdzunaJobProvider(IConfiguration configuration) : IJobSourceProvider
{
    private const int MaxPagesPerSync = 2;
    private const int ResultsPerPage = 50;

    public string ProviderKey => "adzuna";
    public bool RequiresSlug => false;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        const string slug = "india";
        var appId = configuration["ADZUNA_APP_ID"]?.Trim();
        var appKey = configuration["ADZUNA_APP_KEY"]?.Trim();
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(appKey))
            return JobProviderHelpers.FailureResult(ProviderKey, slug,
                "Adzuna is not configured. Set ADZUNA_APP_ID and ADZUNA_APP_KEY on the API service.");

        var keywords = source.DefaultKeywords?.Trim();
        if (string.IsNullOrWhiteSpace(keywords))
            return JobProviderHelpers.FailureResult(ProviderKey, slug,
                "No search keywords were supplied. Add skills/job titles to the candidate profile or enter discovery keywords.");

        var location = string.IsNullOrWhiteSpace(source.SearchLocation) ? "India" : source.SearchLocation.Trim();
        var jobs = new List<JobPosting>();

        for (var page = 1; page <= MaxPagesPerSync; page++)
        {
            var url = $"https://api.adzuna.com/v1/api/jobs/in/search/{page}" +
                      $"?app_id={Uri.EscapeDataString(appId)}" +
                      $"&app_key={Uri.EscapeDataString(appKey)}" +
                      $"&results_per_page={ResultsPerPage}" +
                      $"&what={Uri.EscapeDataString(keywords)}" +
                      $"&where={Uri.EscapeDataString(location)}" +
                      "&content-type=application/json";

            var (success, body, error) = await JobProviderHelpers.SendGetWithRetryAsync(http, url, "Adzuna", ct);
            if (!success || body is null)
                return page == 1
                    ? JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "Adzuna request failed.")
                    : JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);

            if (!JobProviderHelpers.TryParseJson(body, "Adzuna", out var doc, out var parseErr) || doc is null)
                return page == 1
                    ? JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid Adzuna JSON.")
                    : JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("results", out var results) ||
                    results.ValueKind != JsonValueKind.Array)
                {
                    return page == 1
                        ? JobProviderHelpers.FailureResult(ProviderKey, slug, "Adzuna response did not include a results array.")
                        : JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
                }

                var count = 0;
                foreach (var item in results.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    count++;

                    var id = JobProviderHelpers.ReadString(item, "id");
                    var title = JobProviderHelpers.ReadString(item, "title");
                    var company = ReadNested(item, "company", "display_name");
                    var locationName = ReadNested(item, "location", "display_name");
                    var urlValue = JobProviderHelpers.ReadString(item, "redirect_url");
                    var description = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "description"));
                    var contractType = JobProviderHelpers.ReadString(item, "contract_type");
                    var contractTime = JobProviderHelpers.ReadString(item, "contract_time");
                    var salary = FormatSalary(item);
                    var category = ReadNested(item, "category", "label");

                    if (string.IsNullOrWhiteSpace(id))
                        id = string.IsNullOrWhiteSpace(urlValue) ? $"page-{page}-item-{count}" : urlValue;

                    jobs.Add(JobProviderHelpers.BuildJobPosting(
                        provider: ProviderKey,
                        externalId: $"{ProviderKey}:{id}",
                        company: company,
                        title: title,
                        location: locationName,
                        rawUrl: urlValue,
                        description: description,
                        rawEmploymentType: $"{contractTime} {contractType}".Trim(),
                        rawCompensation: salary,
                        extraTagTexts: string.IsNullOrWhiteSpace(category) ? null : [category]));
                }

                if (count < ResultsPerPage)
                    break;
            }
        }

        return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
    }

    private static string ReadNested(JsonElement item, string parent, string child)
    {
        if (item.ValueKind == JsonValueKind.Object &&
            item.TryGetProperty(parent, out var nested) &&
            nested.ValueKind == JsonValueKind.Object)
            return JobProviderHelpers.ReadString(nested, child);
        return "";
    }

    private static string? FormatSalary(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        decimal min = 0;
        decimal max = 0;
        var hasMin = item.TryGetProperty("salary_min", out var minElement) && minElement.TryGetDecimal(out min);
        var hasMax = item.TryGetProperty("salary_max", out var maxElement) && maxElement.TryGetDecimal(out max);
        if (!hasMin && !hasMax) return null;

        var minText = hasMin ? min.ToString("N0", CultureInfo.InvariantCulture) : null;
        var maxText = hasMax ? max.ToString("N0", CultureInfo.InvariantCulture) : null;
        var salary = hasMin && hasMax ? $"₹{minText} - ₹{maxText}" :
            hasMin ? $"From ₹{minText}" : $"Up to ₹{maxText}";
        return ValidationHelpers.SanitizeBounded(salary, 200);
    }
}
