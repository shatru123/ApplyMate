using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ApplyMate.Api;

public sealed class LeverJobProvider : IJobSourceProvider
{
    public string ProviderKey => "lever";
    public bool RequiresSlug => true;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        var slug = source.BoardSlug.Trim();
        var url = $"https://api.lever.co/v0/postings/{Uri.EscapeDataString(slug)}?mode=json";

        var (success, body, error) = await JobProviderHelpers.SendGetWithRetryAsync(http, url, "Lever", ct);
        if (!success || body is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "Lever request failed.");

        if (!JobProviderHelpers.TryParseJson(body, "Lever", out var doc, out var parseErr) || doc is null)
            return JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid Lever JSON.");

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
            {
                var apiErr = root.ValueKind == JsonValueKind.Object ? JobProviderHelpers.ReadString(root, "error") : "";
                var msg = string.IsNullOrWhiteSpace(apiErr)
                    ? "Lever response did not include a postings array."
                    : $"Lever error: {apiErr}";
                return JobProviderHelpers.FailureResult(ProviderKey, slug, msg);
            }

            var company = !string.IsNullOrWhiteSpace(source.DisplayName)
                ? source.DisplayName.Trim()
                : JobProviderHelpers.FormatSlugAsCompany(slug);

            var jobs = new List<JobPosting>();
            var fallbackIndex = 0;

            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                fallbackIndex++;

                var rawId = JobProviderHelpers.ReadString(item, "id");
                var title = JobProviderHelpers.ReadString(item, "text");
                var rawUrl = JobProviderHelpers.ReadString(item, "hostedUrl");
                if (string.IsNullOrWhiteSpace(rawUrl))
                    rawUrl = JobProviderHelpers.ReadString(item, "applyUrl");

                var (location, commitment) = ExtractCategories(item);
                var workplaceType = JobProviderHelpers.ReadString(item, "workplaceType");
                var description = BuildDescription(item);
                var compensation = ExtractSalaryRange(item);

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
                    workplaceTypeHint: workplaceType,
                    rawEmploymentType: commitment,
                    rawCompensation: compensation));
            }

            return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
        }
    }

    private static (string Location, string? Commitment) ExtractCategories(JsonElement item)
    {
        if (!item.TryGetProperty("categories", out var cats) || cats.ValueKind != JsonValueKind.Object)
            return ("", null);

        var location = JobProviderHelpers.ReadString(cats, "location");
        if (string.IsNullOrWhiteSpace(location) &&
            cats.TryGetProperty("allLocations", out var allLocs) &&
            allLocs.ValueKind == JsonValueKind.Array)
        {
            var locs = allLocs.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            if (locs.Count > 0) location = string.Join(", ", locs);
        }

        var commitment = JobProviderHelpers.ReadString(cats, "commitment");
        return (location, string.IsNullOrWhiteSpace(commitment) ? null : commitment);
    }

    private static string BuildDescription(JsonElement item)
    {
        var sb = new StringBuilder();

        var plainDesc = JobProviderHelpers.ReadString(item, "descriptionPlain");
        if (!string.IsNullOrWhiteSpace(plainDesc))
        {
            sb.AppendLine(plainDesc);
        }
        else
        {
            var htmlDesc = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "description"));
            if (!string.IsNullOrWhiteSpace(htmlDesc)) sb.AppendLine(htmlDesc);
        }

        if (item.TryGetProperty("lists", out var lists) && lists.ValueKind == JsonValueKind.Array)
        {
            foreach (var list in lists.EnumerateArray())
            {
                if (list.ValueKind != JsonValueKind.Object) continue;
                var heading = JobProviderHelpers.ReadString(list, "text");
                var content = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(list, "content"));
                if (!string.IsNullOrWhiteSpace(heading))
                {
                    sb.AppendLine();
                    sb.AppendLine(heading + ":");
                }
                if (!string.IsNullOrWhiteSpace(content))
                    sb.AppendLine(content);
            }
        }

        var additionalPlain = JobProviderHelpers.ReadString(item, "additionalPlain");
        if (!string.IsNullOrWhiteSpace(additionalPlain))
        {
            sb.AppendLine();
            sb.AppendLine(additionalPlain);
        }
        else
        {
            var additionalHtml = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "additional"));
            if (!string.IsNullOrWhiteSpace(additionalHtml))
            {
                sb.AppendLine();
                sb.AppendLine(additionalHtml);
            }
        }

        var text = sb.ToString().Trim();
        return text.Length <= 20_000 ? text : text[..20_000];
    }

    private static string? ExtractSalaryRange(JsonElement item)
    {
        if (!item.TryGetProperty("salaryRange", out var range) || range.ValueKind != JsonValueKind.Object)
            return null;

        var min = range.TryGetProperty("min", out var minEl) && minEl.TryGetDecimal(out var minVal) ? minVal : (decimal?)null;
        var max = range.TryGetProperty("max", out var maxEl) && maxEl.TryGetDecimal(out var maxVal) ? maxVal : (decimal?)null;
        if (min is null && max is null) return null;

        var currency = JobProviderHelpers.ReadString(range, "currency");
        var interval = JobProviderHelpers.ReadString(range, "interval");
        var prefix = string.IsNullOrWhiteSpace(currency) ? "" : $"{currency} ";
        var rangeText = (min, max) switch
        {
            (not null, not null) => $"{prefix}{min.Value.ToString("N0", CultureInfo.InvariantCulture)} - {prefix}{max.Value.ToString("N0", CultureInfo.InvariantCulture)}",
            (not null, null) => $"{prefix}{min.Value.ToString("N0", CultureInfo.InvariantCulture)}+",
            (null, not null) => $"Up to {prefix}{max.Value.ToString("N0", CultureInfo.InvariantCulture)}",
            _ => ""
        };

        if (!string.IsNullOrWhiteSpace(interval) && !string.IsNullOrWhiteSpace(rangeText))
            rangeText = $"{rangeText} ({interval})";

        return string.IsNullOrWhiteSpace(rangeText) ? null : rangeText;
    }
}
