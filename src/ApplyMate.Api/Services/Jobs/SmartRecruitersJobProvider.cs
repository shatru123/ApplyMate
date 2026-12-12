using System.Text;
using System.Text.Json;

namespace ApplyMate.Api;

public sealed class SmartRecruitersJobProvider : IJobSourceProvider
{
    private const int PageSize = 100;
    private const int MaxPages = 2; // Cap at 200 postings per sync

    public string ProviderKey => "smartrecruiters";
    public bool RequiresSlug => true;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        var slug = source.BoardSlug.Trim();
        var jobs = new List<JobPosting>();
        var fallbackCompany = !string.IsNullOrWhiteSpace(source.DisplayName)
            ? source.DisplayName.Trim()
            : JobProviderHelpers.FormatSlugAsCompany(slug);

        for (var page = 0; page < MaxPages; page++)
        {
            if (page > 0)
                await Task.Delay(150, ct);

            var offset = page * PageSize;
            var url = offset == 0
                ? $"https://api.smartrecruiters.com/v1/companies/{Uri.EscapeDataString(slug)}/postings?limit={PageSize}"
                : $"https://api.smartrecruiters.com/v1/companies/{Uri.EscapeDataString(slug)}/postings?limit={PageSize}&offset={offset}";

            var (success, body, error) = await JobProviderHelpers.SendGetWithRetryAsync(http, url, "SmartRecruiters", ct);
            if (!success || body is null)
            {
                // If page 0 failed, report failure; if page 2 failed after partial fetch, keep partial or report?
                // Reporting clean failure on page 0 and clean success with fetched postings if page 1 succeeded is resilient.
                if (page == 0)
                    return JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "SmartRecruiters request failed.");
                break;
            }

            if (!JobProviderHelpers.TryParseJson(body, "SmartRecruiters", out var doc, out var parseErr) || doc is null)
            {
                if (page == 0)
                    return JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid SmartRecruiters JSON.");
                break;
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("content", out var contentArray) ||
                    contentArray.ValueKind != JsonValueKind.Array)
                {
                    if (page == 0)
                        return JobProviderHelpers.FailureResult(ProviderKey, slug, "SmartRecruiters response did not include a content array.");
                    break;
                }

                var pageCount = 0;
                foreach (var item in contentArray.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    pageCount++;

                    var rawId = JobProviderHelpers.ReadString(item, "id");
                    var title = JobProviderHelpers.ReadString(item, "name");
                    if (string.IsNullOrWhiteSpace(title))
                        title = JobProviderHelpers.ReadString(item, "title");

                    var company = ExtractCompany(item, fallbackCompany);
                    var (location, isRemoteHint, workplaceHint) = ExtractLocation(item);
                    var rawUrl = ExtractUrl(item);
                    var employmentType = ExtractLabelOrId(item, "typeOfEmployment");
                    var experienceHint = ExtractLabelOrId(item, "experienceLevel");
                    var description = ExtractDescription(item);

                    if (string.IsNullOrWhiteSpace(rawId))
                        rawId = string.IsNullOrWhiteSpace(rawUrl)
                            ? $"page-{page}-item-{pageCount}"
                            : rawUrl.GetHashCode(StringComparison.Ordinal).ToString("x");

                    var externalId = $"{ProviderKey}:{slug}:{rawId}";
                    jobs.Add(JobProviderHelpers.BuildJobPosting(
                        provider: ProviderKey,
                        externalId: externalId,
                        company: company,
                        title: title,
                        location: location,
                        rawUrl: rawUrl,
                        description: description,
                        isRemoteHint: isRemoteHint,
                        workplaceTypeHint: workplaceHint,
                        rawEmploymentType: employmentType,
                        experienceLevelHint: experienceHint));
                }

                var totalFound = root.TryGetProperty("totalFound", out var tf) && tf.TryGetInt32(out var totalVal)
                    ? totalVal
                    : pageCount;

                if (pageCount == 0 || offset + pageCount >= totalFound)
                    break;
            }
        }

        return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
    }

    private static string ExtractCompany(JsonElement item, string fallback)
    {
        if (item.TryGetProperty("company", out var comp) && comp.ValueKind == JsonValueKind.Object)
        {
            var name = JobProviderHelpers.ReadString(comp, "name");
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        return fallback;
    }

    private static (string Location, bool? IsRemoteHint, string? WorkplaceHint) ExtractLocation(JsonElement item)
    {
        if (!item.TryGetProperty("location", out var loc))
            return ("", null, null);

        if (loc.ValueKind == JsonValueKind.String)
            return (loc.GetString()?.Trim() ?? "", null, null);

        if (loc.ValueKind != JsonValueKind.Object)
            return ("", null, null);

        var city = JobProviderHelpers.ReadString(loc, "city");
        var region = JobProviderHelpers.ReadString(loc, "region");
        var country = JobProviderHelpers.ReadString(loc, "country").ToUpperInvariant();
        var parts = new[] { city, region, country }.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase);
        var formatted = string.Join(", ", parts);
        if (string.IsNullOrWhiteSpace(formatted))
            formatted = JobProviderHelpers.ReadString(loc, "fullLocation");

        var isRemote = JobProviderHelpers.ReadNullableBool(loc, "remote");
        var isHybrid = JobProviderHelpers.ReadNullableBool(loc, "hybrid");
        string? workplaceHint = isHybrid == true ? "Hybrid" : (isRemote == true ? "Remote" : null);

        return (formatted, isRemote, workplaceHint);
    }

    private static string ExtractUrl(JsonElement item)
    {
        var applyUrl = JobProviderHelpers.ReadString(item, "applyUrl");
        if (!string.IsNullOrWhiteSpace(applyUrl)) return applyUrl;

        var postingUrl = JobProviderHelpers.ReadString(item, "postingUrl");
        if (!string.IsNullOrWhiteSpace(postingUrl)) return postingUrl;

        return JobProviderHelpers.ReadString(item, "url");
    }

    private static string? ExtractLabelOrId(JsonElement item, string propName)
    {
        if (!item.TryGetProperty(propName, out var el)) return null;
        if (el.ValueKind == JsonValueKind.String) return el.GetString()?.Trim();
        if (el.ValueKind != JsonValueKind.Object) return null;

        var label = JobProviderHelpers.ReadString(el, "label");
        return !string.IsNullOrWhiteSpace(label) ? label : JobProviderHelpers.ReadString(el, "id");
    }

    private static string ExtractDescription(JsonElement item)
    {
        var sb = new StringBuilder();

        if (item.TryGetProperty("jobAd", out var jobAd) &&
            jobAd.ValueKind == JsonValueKind.Object &&
            jobAd.TryGetProperty("sections", out var sections) &&
            sections.ValueKind == JsonValueKind.Object)
        {
            var sectionOrder = new[] { "companyDescription", "jobDescription", "qualifications", "additionalInformation" };
            foreach (var key in sectionOrder)
            {
                if (!sections.TryGetProperty(key, out var sec) || sec.ValueKind != JsonValueKind.Object)
                    continue;
                var heading = JobProviderHelpers.ReadString(sec, "title");
                var body = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(sec, "text"));
                if (!string.IsNullOrWhiteSpace(heading))
                {
                    sb.AppendLine(heading + ":");
                }
                if (!string.IsNullOrWhiteSpace(body))
                {
                    sb.AppendLine(body);
                    sb.AppendLine();
                }
            }
        }

        if (sb.Length == 0)
        {
            var dept = ExtractLabelOrId(item, "department");
            var func = ExtractLabelOrId(item, "function");
            var parts = new[] { dept, func }.Where(x => !string.IsNullOrWhiteSpace(x));
            sb.Append(string.Join(" | ", parts));
        }

        var text = sb.ToString().Trim();
        return text.Length <= 20_000 ? text : text[..20_000];
    }
}
