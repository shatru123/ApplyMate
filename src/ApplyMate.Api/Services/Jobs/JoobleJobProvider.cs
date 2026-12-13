using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace ApplyMate.Api;

/// <summary>
/// Searches Jooble's India job-search index. Returned listings are aggregator results,
/// so candidates must verify the employer and final application destination themselves.
/// </summary>
public sealed class JoobleJobProvider(IConfiguration configuration) : IJobSourceProvider
{
    private const int MaxPagesPerSync = 2;
    private const int ResultsPerPage = 50;

    public string ProviderKey => "jooble";
    public bool RequiresSlug => false;

    public async Task<ProviderFetchResult> FetchAsync(JobSource source, HttpClient http, CancellationToken ct)
    {
        const string slug = "india";
        var apiKey = configuration["JOOBLE_API_KEY"]?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
            return JobProviderHelpers.FailureResult(ProviderKey, slug,
                "Jooble is not configured. Set JOOBLE_API_KEY on the API service.");

        var keywords = source.DefaultKeywords?.Trim();
        if (string.IsNullOrWhiteSpace(keywords))
            return JobProviderHelpers.FailureResult(ProviderKey, slug,
                "No search keywords were supplied. Add skills/job titles to the candidate profile or enter discovery keywords.");

        var location = string.IsNullOrWhiteSpace(source.SearchLocation) ? "India" : source.SearchLocation.Trim();
        var jobs = new List<JobPosting>();
        var endpoint = $"https://in.jooble.org/api/{Uri.EscapeDataString(apiKey)}";

        for (var page = 1; page <= MaxPagesPerSync; page++)
        {
            var payload = new
            {
                keywords,
                location,
                page,
                ResultOnPage = ResultsPerPage
            };

            var (success, body, error) = await SendPostWithRetryAsync(http, endpoint, payload, ct);
            if (!success || body is null)
                return page == 1
                    ? JobProviderHelpers.FailureResult(ProviderKey, slug, error ?? "Jooble request failed.")
                    : JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);

            if (!JobProviderHelpers.TryParseJson(body, "Jooble", out var doc, out var parseErr) || doc is null)
                return page == 1
                    ? JobProviderHelpers.FailureResult(ProviderKey, slug, parseErr ?? "Invalid Jooble JSON.")
                    : JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("jobs", out var items) ||
                    items.ValueKind != JsonValueKind.Array)
                {
                    return page == 1
                        ? JobProviderHelpers.FailureResult(ProviderKey, slug, "Jooble response did not include a jobs array.")
                        : JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
                }

                var count = 0;
                foreach (var item in items.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    count++;

                    var id = JobProviderHelpers.ReadString(item, "id");
                    var title = JobProviderHelpers.ReadString(item, "title");
                    var company = JobProviderHelpers.ReadString(item, "company");
                    var locationName = JobProviderHelpers.ReadString(item, "location");
                    var link = JobProviderHelpers.ReadString(item, "link");
                    var description = JobProviderHelpers.SanitizeHtmlToText(JobProviderHelpers.ReadString(item, "snippet"));
                    var salary = JobProviderHelpers.ReadString(item, "salary");
                    var type = JobProviderHelpers.ReadString(item, "type");
                    var sourceName = JobProviderHelpers.ReadString(item, "source");

                    if (string.IsNullOrWhiteSpace(id))
                        id = string.IsNullOrWhiteSpace(link) ? $"page-{page}-item-{count}" : link;

                    jobs.Add(JobProviderHelpers.BuildJobPosting(
                        provider: ProviderKey,
                        externalId: $"{ProviderKey}:{id}",
                        company: string.IsNullOrWhiteSpace(company) ? sourceName : company,
                        title: title,
                        location: locationName,
                        rawUrl: link,
                        description: description,
                        rawEmploymentType: type,
                        rawCompensation: salary));
                }

                if (count < ResultsPerPage)
                    break;
            }
        }

        return JobProviderHelpers.SuccessResult(ProviderKey, slug, jobs);
    }

    private static async Task<(bool Success, string? Body, string? ErrorMessage)> SendPostWithRetryAsync<T>(
        HttpClient http,
        string url,
        T payload,
        CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.TryAddWithoutValidation("User-Agent", "ApplyMate/1.0 (+https://localhost)");
            HttpResponseMessage? response = null;
            try
            {
                response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
                if (response.IsSuccessStatusCode)
                    return (true, await response.Content.ReadAsStringAsync(ct), null);

                if ((response.StatusCode == HttpStatusCode.TooManyRequests ||
                     response.StatusCode == HttpStatusCode.ServiceUnavailable) && attempt == 0)
                {
                    var delay = response.Headers.RetryAfter?.Delta is { } retry && retry > TimeSpan.Zero
                        ? (retry > TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : retry)
                        : TimeSpan.FromMilliseconds(350);
                    response.Dispose();
                    await Task.Delay(delay, ct);
                    continue;
                }

                return (false, null, $"Jooble returned HTTP {(int)response.StatusCode}.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return (false, null, "Jooble request timed out.");
            }
            catch (HttpRequestException ex)
            {
                return (false, null, $"Jooble network failure: {ValidationHelpers.SanitizeBounded(ex.Message, 200)}");
            }
            finally
            {
                response?.Dispose();
            }
        }

        return (false, null, "Jooble request failed after transient retry.");
    }
}
