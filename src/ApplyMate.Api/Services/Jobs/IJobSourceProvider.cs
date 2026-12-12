using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApplyMate.Api;

public sealed record ProviderFetchResult(
    IReadOnlyList<JobPosting> Jobs,
    ProviderSyncReport Report);

public interface IJobSourceProvider
{
    string ProviderKey { get; }
    bool RequiresSlug { get; }
    Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct);
}

internal static partial class JobProviderHelpers
{
    private static readonly HashSet<string> TrackingQueryParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "yclid", "mc_cid", "mc_eid",
        "ref", "ref_src", "source", "src", "trk",
        "lever-via", "lever-origin", "gh_src", "utm_source",
        "utm_medium", "utm_campaign", "utm_term", "utm_content"
    };

    public static async Task<(bool Success, string? Body, string? ErrorMessage)> SendGetWithRetryAsync(
        HttpClient http,
        string url,
        string providerName,
        CancellationToken ct)
    {
        const int maxAttempts = 2; // Initial request + 1 transient retry on 429/503
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "ApplyMate/1.0 (+https://localhost)");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            HttpResponseMessage? response = null;
            try
            {
                response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
                var statusCode = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(ct);
                    return (true, body, null);
                }

                if ((statusCode == 429 || statusCode == 503) && attempt == 0)
                {
                    var delay = ResolveRetryDelay(response);
                    response.Dispose();
                    await Task.Delay(delay, ct);
                    continue;
                }

                var errorDetail = statusCode switch
                {
                    404 => $"{providerName} board or endpoint was not found (HTTP 404).",
                    429 => $"{providerName} rate limit exceeded (HTTP 429).",
                    503 => $"{providerName} service temporarily unavailable (HTTP 503).",
                    _ => $"{providerName} returned HTTP {statusCode}."
                };
                return (false, null, errorDetail);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, null, $"{providerName} request timed out.");
            }
            catch (HttpRequestException ex)
            {
                return (false, null, $"{providerName} network failure: {ValidationHelpers.SanitizeBounded(ex.Message, 200)}");
            }
            finally
            {
                response?.Dispose();
            }
        }

        return (false, null, $"{providerName} request failed after transient retry.");
    }

    private static TimeSpan ResolveRetryDelay(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
            return delta <= TimeSpan.FromSeconds(2) ? delta : TimeSpan.FromSeconds(2);
        return TimeSpan.FromMilliseconds(350);
    }

    public static bool TryParseJson(string rawJson, string providerName, out JsonDocument? doc, out string? errorMessage)
    {
        try
        {
            doc = JsonDocument.Parse(rawJson);
            errorMessage = null;
            return true;
        }
        catch (JsonException)
        {
            doc = null;
            errorMessage = $"{providerName} returned invalid JSON.";
            return false;
        }
    }

    public static ProviderFetchResult FailureResult(string provider, string boardSlug, string errorMessage) =>
        new([], new ProviderSyncReport(provider, boardSlug, false, 0, ValidationHelpers.SanitizeBounded(errorMessage, 1000)));

    public static ProviderFetchResult SuccessResult(string provider, string boardSlug, IReadOnlyList<JobPosting> jobs) =>
        new(jobs, new ProviderSyncReport(provider, boardSlug, true, jobs.Count, null));

    public static string ReadString(JsonElement obj, string property)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(property, out var prop))
            return "";

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString()?.Trim() ?? "",
            JsonValueKind.Number => prop.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }

    public static bool? ReadNullableBool(JsonElement obj, string property)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(property, out var prop))
            return null;

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(prop.GetString(), out var parsed) => parsed,
            _ => null
        };
    }

    public static string SanitizeHtmlToText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";

        var text = WebUtility.HtmlDecode(raw);
        // Handle double-encoded HTML commonly returned by Greenhouse boards
        if (text.Contains("<", StringComparison.Ordinal) &&
            (text.Contains("&lt;", StringComparison.OrdinalIgnoreCase) || text.Contains("&gt;", StringComparison.OrdinalIgnoreCase)))
        {
            text = WebUtility.HtmlDecode(text);
        }

        text = ScriptAndStyleRegex().Replace(text, " ");
        text = BreakTagRegex().Replace(text, "\n");
        text = ListItemOpenRegex().Replace(text, "\n- ");
        text = ListItemCloseRegex().Replace(text, "\n");
        text = HtmlTagRegex().Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);

        var lines = text.Split('\n')
            .Select(l => HorizontalWhitespaceRegex().Replace(l, " ").Trim())
            .ToList();

        var cleaned = string.Join('\n', lines);
        cleaned = ExcessiveNewlinesRegex().Replace(cleaned, "\n\n").Trim();

        return cleaned.Length <= 20_000 ? cleaned : cleaned[..20_000];
    }

    public static (string Url, string CanonicalUrl, string LinkStatus) ValidateAndNormalizeUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return ("", "", "Unverified");

        var trimmed = rawUrl.Trim();
        if (!ValidationHelpers.IsSafeHttpUrl(trimmed, allowLocalhost: false))
            return ("", "", "Broken");

        var boundedUrl = ValidationHelpers.SanitizeBounded(trimmed, 2048);
        var canonical = ComputeCanonicalUrl(boundedUrl);
        return (boundedUrl, canonical, "Valid");
    }

    public static string ComputeCanonicalUrl(string? safeUrl)
    {
        if (string.IsNullOrWhiteSpace(safeUrl)) return "";
        if (!Uri.TryCreate(safeUrl.Trim(), UriKind.Absolute, out var uri)) return "";
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return "";

        var builder = new UriBuilder(uri)
        {
            Scheme = uri.Scheme.ToLowerInvariant(),
            Host = uri.Host.ToLowerInvariant(),
            Fragment = ""
        };

        if ((builder.Scheme == "http" && builder.Port == 80) ||
            (builder.Scheme == "https" && builder.Port == 443))
        {
            builder.Port = -1;
        }

        var path = builder.Path;
        if (path.Length > 1 && path.EndsWith('/'))
            builder.Path = path.TrimEnd('/');

        if (!string.IsNullOrEmpty(uri.Query))
        {
            var rawQuery = uri.Query.TrimStart('?');
            var pairs = rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(segment =>
                {
                    var eq = segment.IndexOf('=');
                    var key = eq >= 0 ? segment[..eq] : segment;
                    return (Key: Uri.UnescapeDataString(key), Raw: segment);
                })
                .Where(p => !string.IsNullOrWhiteSpace(p.Key) &&
                            !p.Key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) &&
                            !TrackingQueryParams.Contains(p.Key))
                .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Raw);

            builder.Query = string.Join('&', pairs);
        }

        var result = builder.Uri.AbsoluteUri;
        return result.Length <= 2048 ? result : result[..2048];
    }

    public static string ComputeCanonicalKey(string company, string title, string canonicalUrl, string externalId)
    {
        var normCompany = NormalizeKeySegment(company);
        var normTitle = NormalizeKeySegment(title);
        var urlPart = !string.IsNullOrWhiteSpace(canonicalUrl)
            ? canonicalUrl.Trim().ToLowerInvariant()
            : externalId.Trim().ToLowerInvariant();

        var key = $"{normCompany}|{normTitle}|{urlPart}";
        return key.Length <= 400 ? key : key[..400];
    }

    private static string NormalizeKeySegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var collapsed = KeyCleanRegex().Replace(value.Trim().ToLowerInvariant(), " ").Trim();
        return collapsed;
    }

    public static string FormatSlugAsCompany(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return "Unknown Company";
        var parts = slug.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries)
            .Select(p => char.ToUpperInvariant(p[0]) + p[1..]);
        return string.Join(' ', parts);
    }

    public static JobPosting BuildJobPosting(
        string provider,
        string externalId,
        string company,
        string title,
        string? location,
        string? rawUrl,
        string? description,
        bool? isRemoteHint = null,
        string? workplaceTypeHint = null,
        string? rawEmploymentType = null,
        string? rawCompensation = null,
        string? experienceLevelHint = null,
        IEnumerable<string>? extraTagTexts = null)
    {
        var now = DateTime.UtcNow;
        var cleanTitle = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(title) ? "Untitled Role" : title, 500);
        var cleanCompany = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(company) ? "Unknown Company" : company, 300);
        var cleanLocation = ValidationHelpers.SanitizeBounded(location, 300);
        var cleanDescription = description ?? "";
        var (safeUrl, canonicalUrl, linkStatus) = ValidateAndNormalizeUrl(rawUrl);

        var (requiredSkills, preferredSkills) = SkillTaxonomy.ExtractRequiredAndPreferredSkills(cleanTitle, cleanDescription);

        if (extraTagTexts is not null)
        {
            var tagBlob = string.Join(", ", extraTagTexts.Where(t => !string.IsNullOrWhiteSpace(t)));
            foreach (var tagSkill in SkillTaxonomy.ExtractSkills(tagBlob))
            {
                if (!requiredSkills.Contains(tagSkill, StringComparer.OrdinalIgnoreCase) &&
                    !preferredSkills.Contains(tagSkill, StringComparer.OrdinalIgnoreCase))
                {
                    requiredSkills.Add(tagSkill);
                }
            }
        }

        var workMode = SkillTaxonomy.ExtractWorkMode(cleanTitle, cleanLocation, cleanDescription, isRemoteHint, workplaceTypeHint);
        var isRemote = workMode.Equals("Remote", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(cleanLocation) && isRemote)
            cleanLocation = "Remote";

        var employmentType = SkillTaxonomy.ExtractEmploymentType(rawEmploymentType, cleanTitle, cleanDescription);
        var minYears = SkillTaxonomy.ExtractMinYearsExperience(cleanTitle, cleanDescription);
        var experienceLevel = SkillTaxonomy.ExtractExperienceLevel(cleanTitle, cleanDescription, minYears);
        if (experienceLevel == "Unspecified" && !string.IsNullOrWhiteSpace(experienceLevelHint))
            experienceLevel = SkillTaxonomy.ExtractExperienceLevel(experienceLevelHint, null, minYears);

        var compensationText = SkillTaxonomy.ExtractCompensationText(rawCompensation, cleanDescription);
        var boundedExternalId = ValidationHelpers.SanitizeBounded(externalId, 300);
        var canonicalKey = ComputeCanonicalKey(cleanCompany, cleanTitle, canonicalUrl, boundedExternalId);

        var requirementsJson = JsonSerializer.Serialize(new
        {
            requiredSkills,
            preferredSkills,
            minYearsExperience = minYears,
            experienceLevel,
            workMode,
            employmentType,
            compensationText
        });

        return new JobPosting
        {
            ExternalId = boundedExternalId,
            Source = ValidationHelpers.SanitizeBounded(provider, 60),
            Company = cleanCompany,
            Title = cleanTitle,
            Location = cleanLocation,
            Url = safeUrl,
            CanonicalUrl = canonicalUrl,
            CanonicalKey = canonicalKey,
            Description = cleanDescription,
            IsRemote = isRemote,
            WorkMode = ValidationHelpers.SanitizeBounded(workMode, 40),
            EmploymentType = ValidationHelpers.SanitizeBounded(employmentType, 60),
            ExperienceLevel = ValidationHelpers.SanitizeBounded(experienceLevel, 60),
            MinYearsExperience = minYears,
            CompensationText = compensationText,
            Skills = requiredSkills,
            PreferredSkills = preferredSkills,
            RequirementsJson = requirementsJson,
            LinkStatus = linkStatus,
            DiscoveredAtUtc = now,
            LastSeenAtUtc = now,
            IsStale = false
        };
    }

    [GeneratedRegex(@"(?is)<(?:script|style)\b[^>]*>.*?</(?:script|style)>")]
    private static partial Regex ScriptAndStyleRegex();

    [GeneratedRegex(@"(?i)<(?:br\s*/?|/p|/div|/h[1-6]|/tr)>")]
    private static partial Regex BreakTagRegex();

    [GeneratedRegex(@"(?i)<li\b[^>]*>")]
    private static partial Regex ListItemOpenRegex();

    [GeneratedRegex(@"(?i)</li>")]
    private static partial Regex ListItemCloseRegex();

    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z][a-zA-Z0-9:-]*(?:\s+[^<>]*)?/?\s*>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"[ \t\u00A0]+")]
    private static partial Regex HorizontalWhitespaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExcessiveNewlinesRegex();

    [GeneratedRegex(@"[^a-z0-9+#]+")]
    private static partial Regex KeyCleanRegex();
}
