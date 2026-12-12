using System.Text.Json;

namespace ApplyMate.Api;

public sealed class RemotiveJobProvider : IJobSourceProvider
{
    public string ProviderKey => "remotive";
    public bool RequiresSlug => false;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        var slug = string.IsNullOrWhiteSpace(source.BoardSlug) ? "global" : source.BoardSlug.Trim();
        var url = "https://remotive.com/api/remote-jobs?limit=50";
        if (!string.IsNullOrWhiteSpace(source.DefaultKeywords))
            url += $"&search={Uri.EscapeDataString(source.DefaultKeywords.Trim())}";

        var (success, body, error) = await JobProviderHelpers.SendGetWithRetryAsync(http, url, "Remotive", ct);
        if (!success || body is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "Remotive request failed.");

        if (!JobProviderHelpers.TryParseJson(body, "Remotive", out var doc, out var parseErr) || doc is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid Remotive JSON.");

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("jobs", out var jobsArray) ||
                jobsArray.ValueKind != JsonValueKind.Array)
            {
                return JobProviderHelpers.FailureResult(ProviderKey, slug, "Remotive response did not include a jobs array.");
            }

            var jobs = new List<JobPosting>();
            var fallbackIndex = 0;

            foreach (var item in jobsArray.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                fallbackIndex++;

                var rawId = JobProviderHelpers.ReadString(item, "id");
                var title = JobProviderHelpers.ReadString(item, "title");
                var company = JobProviderHelpers.ReadString(item, "company_name");
                var rawUrl = JobProviderHelpers.ReadString(item, "url");
                var location = JobProviderHelpers.ReadString(item, "candidate_required_location");
                var jobType = JobProviderHelpers.ReadString(item, "job_type");
                var salary = JobProviderHelpers.ReadString(item, "salary");
                var description = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "description"));

                var tags = new List<string>();
                if (item.TryGetProperty("tags", out var tagsEl) && tagsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in tagsEl.EnumerateArray())
                    {
                        if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                            tags.Add(t.GetString()!.Trim());
                    }
                }

                if (string.IsNullOrWhiteSpace(rawId))
                    rawId = string.IsNullOrWhiteSpace(rawUrl) ? $"item-{fallbackIndex}" : rawUrl.GetHashCode(StringComparison.Ordinal).ToString("x");

                var externalId = $"{ProviderKey}:{rawId}";
                jobs.Add(JobProviderHelpers.BuildJobPosting(
                    provider: ProviderKey,
                    externalId: externalId,
                    company: company,
                    title: title,
                    location: string.IsNullOrWhiteSpace(location) ? "Remote" : location,
                    rawUrl: rawUrl,
                    description: description,
                    isRemoteHint: true,
                    rawEmploymentType: jobType,
                    rawCompensation: salary,
                    extraTagTexts: tags));
            }

            return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
        }
    }
}
