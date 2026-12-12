using System.Text.Json;

namespace ApplyMate.Api;

public sealed class AshbyJobProvider : IJobSourceProvider
{
    public string ProviderKey => "ashby";
    public bool RequiresSlug => true;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        var slug = source.BoardSlug.Trim();
        var url = $"https://api.ashbyhq.com/posting-api/job-board/{Uri.EscapeDataString(slug)}?includeCompensation=true";

        var (success, body, error) = await JobProviderHelpers.SendGetWithRetryAsync(http, url, "Ashby", ct);
        if (!success || body is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "Ashby request failed.");

        if (!JobProviderHelpers.TryParseJson(body, "Ashby", out var doc, out var parseErr) || doc is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid Ashby JSON.");

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("jobs", out var jobsArray) ||
                jobsArray.ValueKind != JsonValueKind.Array)
            {
                return JobProviderHelpers.FailureResult(ProviderKey, slug, "Ashby response did not include a jobs array.");
            }

            var company = !string.IsNullOrWhiteSpace(source.DisplayName)
                ? source.DisplayName.Trim()
                : JobProviderHelpers.FormatSlugAsCompany(slug);

            var jobs = new List<JobPosting>();
            var fallbackIndex = 0;

            foreach (var item in jobsArray.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                fallbackIndex++;

                var rawId = JobProviderHelpers.ReadString(item, "id");
                var title = JobProviderHelpers.ReadString(item, "title");
                var rawUrl = JobProviderHelpers.ReadString(item, "jobUrl");
                if (string.IsNullOrWhiteSpace(rawUrl))
                    rawUrl = JobProviderHelpers.ReadString(item, "applyUrl");

                var location = ExtractLocation(item);
                var isRemote = JobProviderHelpers.ReadNullableBool(item, "isRemote");
                var workplaceType = JobProviderHelpers.ReadString(item, "workplaceType");
                var employmentType = JobProviderHelpers.ReadString(item, "employmentType");
                var compensation = ExtractCompensation(item);

                var plainDesc = JobProviderHelpers.ReadString(item, "descriptionPlain");
                var description = !string.IsNullOrWhiteSpace(plainDesc)
                    ? (plainDesc.Length <= 20_000 ? plainDesc : plainDesc[..20_000])
                    : JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "descriptionHtml"));

                if (string.IsNullOrWhiteSpace(rawId))
                    rawId = string.IsNullOrWhiteSpace(rawUrl) ? $"item-{fallbackIndex}" : rawUrl.GetHashCode(StringComparison.Ordinal).ToString("x");

                var externalId = $"{ProviderKey}:{slug}:{rawId}";
                jobs.Add(JobProviderHelpers.BuildJobPosting(
                    provider: ProviderKey,
                    externalId: externalId,
                    company: company,
                    title: title,
                    location: location,
                    rawUrl: rawUrl,
                    description: description,
                    isRemoteHint: isRemote,
                    workplaceTypeHint: workplaceType,
                    rawEmploymentType: employmentType,
                    rawCompensation: compensation));
            }

            return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
        }
    }

    private static string ExtractLocation(JsonElement item)
    {
        if (item.TryGetProperty("location", out var loc))
        {
            if (loc.ValueKind == JsonValueKind.String)
            {
                var str = loc.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(str)) return str;
            }
            else if (loc.ValueKind == JsonValueKind.Object)
            {
                var name = JobProviderHelpers.ReadString(loc, "name");
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }
        }

        if (item.TryGetProperty("secondaryLocations", out var secondary) && secondary.ValueKind == JsonValueKind.Array)
        {
            var names = secondary.EnumerateArray()
                .Select(s => s.ValueKind == JsonValueKind.Object
                    ? JobProviderHelpers.ReadString(s, "location")
                    : (s.ValueKind == JsonValueKind.String ? s.GetString()?.Trim() ?? "" : ""))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
            if (names.Count > 0) return string.Join(", ", names);
        }

        return "";
    }

    private static string? ExtractCompensation(JsonElement item)
    {
        if (!item.TryGetProperty("compensation", out var comp) || comp.ValueKind == JsonValueKind.Null)
            return null;

        if (comp.ValueKind == JsonValueKind.String)
            return comp.GetString()?.Trim();

        if (comp.ValueKind != JsonValueKind.Object)
            return null;

        var tierSummary = JobProviderHelpers.ReadString(comp, "compensationTierSummary");
        if (!string.IsNullOrWhiteSpace(tierSummary))
            return tierSummary;

        var scrapeable = JobProviderHelpers.ReadString(comp, "scrapeableCompensationSalarySummary");
        if (!string.IsNullOrWhiteSpace(scrapeable))
            return scrapeable;

        return null;
    }
}
