using System.Text.Json;

namespace ApplyMate.Api;

public sealed class GreenhouseJobProvider : IJobSourceProvider
{
    public string ProviderKey => "greenhouse";
    public bool RequiresSlug => true;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        var slug = source.BoardSlug.Trim();
        var url = $"https://boards-api.greenhouse.io/v1/boards/{Uri.EscapeDataString(slug)}/jobs?content=true";

        var (success, body, error) = await JobProviderHelpers.SendGetWithRetryAsync(http, url, "Greenhouse", ct);
        if (!success || body is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "Greenhouse request failed.");

        if (!JobProviderHelpers.TryParseJson(body, "Greenhouse", out var doc, out var parseErr) || doc is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid Greenhouse JSON.");

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("jobs", out var jobsArray) ||
                jobsArray.ValueKind != JsonValueKind.Array)
            {
                return JobProviderHelpers.FailureResult(ProviderKey, slug, "Greenhouse response did not include a jobs array.");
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
                var rawUrl = JobProviderHelpers.ReadString(item, "absolute_url");
                var location = ExtractLocation(item);
                var description = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "content"));
                var (rawEmploymentType, rawCompensation) = ExtractMetadata(item);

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
                    rawEmploymentType: rawEmploymentType,
                    rawCompensation: rawCompensation));
            }

            return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
        }
    }

    private static string ExtractLocation(JsonElement item)
    {
        if (item.TryGetProperty("location", out var loc))
        {
            if (loc.ValueKind == JsonValueKind.Object)
            {
                var name = JobProviderHelpers.ReadString(loc, "name");
                if (!string.IsNullOrWhiteSpace(name)) return name;
            }
            else if (loc.ValueKind == JsonValueKind.String)
            {
                var str = loc.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(str)) return str;
            }
        }

        if (item.TryGetProperty("offices", out var offices) && offices.ValueKind == JsonValueKind.Array)
        {
            var names = offices.EnumerateArray()
                .Where(o => o.ValueKind == JsonValueKind.Object)
                .Select(o => JobProviderHelpers.ReadString(o, "name"))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
            if (names.Count > 0) return string.Join(", ", names);
        }

        return "";
    }

    private static (string? EmploymentType, string? Compensation) ExtractMetadata(JsonElement item)
    {
        if (!item.TryGetProperty("metadata", out var metadata) || metadata.ValueKind != JsonValueKind.Array)
            return (null, null);

        string? employmentType = null;
        string? compensation = null;

        foreach (var entry in metadata.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            var name = JobProviderHelpers.ReadString(entry, "name");
            var val = JobProviderHelpers.ReadString(entry, "value");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(val)) continue;

            if (employmentType is null &&
                (name.Contains("employment", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("commitment", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("job type", StringComparison.OrdinalIgnoreCase)))
            {
                employmentType = val;
            }
            else if (compensation is null &&
                     (name.Contains("salary", StringComparison.OrdinalIgnoreCase) ||
                      name.Contains("compensation", StringComparison.OrdinalIgnoreCase) ||
                      name.Contains("pay", StringComparison.OrdinalIgnoreCase)))
            {
                compensation = val;
            }
        }

        return (employmentType, compensation);
    }
}
