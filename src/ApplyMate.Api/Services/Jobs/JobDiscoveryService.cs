using System.Text.Json;
using Microsoft.Extensions.Configuration;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed class DuplicateJobSourceException(string message) : Exception(message);

public sealed record JobDiscoveryRunSummary(
    DiscoveryRun Run,
    int Received,
    int Added,
    int Updated,
    int DuplicatesSkipped,
    int JobsMarkedStale,
    int TotalStored,
    IReadOnlyList<ProviderSyncReport> Reports,
    IReadOnlyList<JobPosting> Jobs);

public sealed partial class JobDiscoveryService
{
    private readonly AppDbContext _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IReadOnlyDictionary<string, IJobSourceProvider> _providers;
    private readonly ILogger<JobDiscoveryService>? _logger;

    public JobDiscoveryService(
        AppDbContext db,
        IHttpClientFactory httpClientFactory,
        IEnumerable<IJobSourceProvider> providers,
        ILogger<JobDiscoveryService>? logger = null)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        var providerList = providers?.ToList() ?? [];
        if (providerList.Count == 0)
        {
            providerList =
            [
                new GreenhouseJobProvider(),
                new LeverJobProvider(),
                new AshbyJobProvider(),
                new SmartRecruitersJobProvider(),
                new RemotiveJobProvider(),
                new AdzunaJobProvider(new ConfigurationBuilder().Build()),
                new JoobleJobProvider(new ConfigurationBuilder().Build())
            ];
        }

        _providers = providerList.ToDictionary(p => p.ProviderKey, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsValidSlug(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) && ValidSlugRegex().IsMatch(slug.Trim());

    public bool IsSupportedProvider(string? provider) =>
        !string.IsNullOrWhiteSpace(provider) && _providers.ContainsKey(provider.Trim());

    public async Task<List<JobSource>> GetSourcesAsync(CancellationToken ct = default) =>
        await _db.JobSources
            .AsNoTracking()
            .OrderBy(x => x.Provider)
            .ThenBy(x => x.BoardSlug)
            .ToListAsync(ct);

    public async Task<JobSource> CreateSourceAsync(CreateJobSourceRequest request, CancellationToken ct = default)
    {
        if (request is null)
            throw new ArgumentException("Request body is required.");

        var providerKey = request.Provider?.Trim().ToLowerInvariant() ?? "";
        if (!_providers.TryGetValue(providerKey, out var provider))
        {
            throw new ArgumentException(
                "Unsupported job provider. Supported providers: greenhouse, lever, ashby, smartrecruiters, remotive, adzuna, jooble.");
        }

        string slug;
        if (provider.RequiresSlug)
        {
            if (!IsValidSlug(request.BoardSlug))
                throw new ArgumentException("BoardSlug must be 1-80 characters using only letters, numbers, '-' or '_'.");
            slug = request.BoardSlug.Trim();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(request.BoardSlug))
            {
                slug = "global";
            }
            else
            {
                if (!IsValidSlug(request.BoardSlug))
                    throw new ArgumentException("BoardSlug must be 1-80 characters using only letters, numbers, '-' or '_'.");
                slug = request.BoardSlug.Trim();
            }
        }

        var existingSources = await _db.JobSources.AsNoTracking().ToListAsync(ct);
        if (existingSources.Any(s =>
                s.Provider.Equals(providerKey, StringComparison.OrdinalIgnoreCase) &&
                s.BoardSlug.Equals(slug, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateJobSourceException($"A job source for '{providerKey}/{slug}' already exists.");
        }

        var defaultDisplayName = providerKey switch
        {
            "remotive" => "Remotive Remote Jobs",
            "adzuna" => "Adzuna India Jobs",
            "jooble" => "Jooble India Jobs",
            _ => provider.RequiresSlug ? JobProviderHelpers.FormatSlugAsCompany(slug) : $"{providerKey} Jobs"
        };
        var displayName = ValidationHelpers.SanitizeOptionalBounded(request.DisplayName, 200)
            ?? defaultDisplayName;

        var source = new JobSource
        {
            Provider = providerKey,
            BoardSlug = slug,
            DisplayName = displayName,
            Enabled = request.Enabled,
            DefaultKeywords = ValidationHelpers.SanitizeOptionalBounded(request.DefaultKeywords, 300),
            LastSyncStatus = "Never",
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.JobSources.Add(source);
        await _db.SaveChangesAsync(ct);
        return source;
    }

    public async Task<JobSource?> UpdateSourceAsync(Guid id, UpdateJobSourceRequest request, CancellationToken ct = default)
    {
        var source = await _db.JobSources.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (source is null) return null;

        if (request.DisplayName is not null)
        {
            var sanitized = ValidationHelpers.SanitizeBounded(request.DisplayName, 200);
            if (!string.IsNullOrWhiteSpace(sanitized))
                source.DisplayName = sanitized;
        }

        if (request.Enabled is not null)
            source.Enabled = request.Enabled.Value;

        if (request.DefaultKeywords is not null)
            source.DefaultKeywords = ValidationHelpers.SanitizeOptionalBounded(request.DefaultKeywords, 300);

        await _db.SaveChangesAsync(ct);
        return source;
    }

    public async Task<bool> DeleteSourceAsync(Guid id, CancellationToken ct = default)
    {
        var source = await _db.JobSources.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (source is null) return false;

        _db.JobSources.Remove(source);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<JobDiscoveryRequest> ApplyCandidateSearchDefaultsAsync(JobDiscoveryRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request.Keywords))
            return request;

        // Aggregator searches become useful immediately after a candidate adds their skills
        // and target roles. Keep the query grounded in candidate-entered profile facts.
        var profile = await _db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (profile is null)
            return request;

        var terms = (profile.PreferredJobTitles ?? [])
            .Concat(string.IsNullOrWhiteSpace(profile.Headline) ? [] : [profile.Headline])
            .Concat(profile.Skills ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        if (terms.Count == 0)
            return request;

        // Comma-separated clauses are OR-matched by MatchesKeywords; each phrase remains intact.
        var generated = string.Join(", ", terms);
        if (generated.Length > 250)
            generated = generated[..250];

        return request with { Keywords = generated };
    }

    public async Task<List<JobPosting>> DiscoverAsync(JobDiscoveryRequest request, CancellationToken ct = default)
    {
        request = await ApplyCandidateSearchDefaultsAsync(request, ct);
        var savedSources = await _db.JobSources.AsNoTracking().ToListAsync(ct);
        var execution = await ExecuteDiscoveryFetchAsync(request, savedSources, ct);
        return execution.DedupedJobs;
    }

    public async Task<JobDiscoveryRunSummary> RunDiscoveryAndPersistAsync(JobDiscoveryRequest request, CancellationToken ct = default)
    {
        request = await ApplyCandidateSearchDefaultsAsync(request, ct);
        var startedAt = DateTime.UtcNow;
        var savedSources = await _db.JobSources.ToListAsync(ct);

        var execution = await ExecuteDiscoveryFetchAsync(request, savedSources, ct);
        var now = DateTime.UtcNow;

        var existingJobs = await _db.JobPostings.ToListAsync(ct);
        var byExternalId = new Dictionary<string, JobPosting>(StringComparer.OrdinalIgnoreCase);
        var byCanonicalKey = new Dictionary<string, JobPosting>(StringComparer.OrdinalIgnoreCase);
        var byCanonicalUrl = new Dictionary<string, JobPosting>(StringComparer.OrdinalIgnoreCase);

        foreach (var existing in existingJobs)
        {
            if (!string.IsNullOrWhiteSpace(existing.ExternalId))
                byExternalId.TryAdd(existing.ExternalId, existing);
            if (!string.IsNullOrWhiteSpace(existing.CanonicalKey))
                byCanonicalKey.TryAdd(existing.CanonicalKey, existing);
            if (!string.IsNullOrWhiteSpace(existing.CanonicalUrl))
                byCanonicalUrl.TryAdd(existing.CanonicalUrl, existing);
        }

        var added = 0;
        var updated = 0;
        var duplicatesSkipped = execution.WithinBatchDuplicatesSkipped;
        var touchedIds = new HashSet<Guid>();
        var persistedJobs = new List<JobPosting>(execution.DedupedJobs.Count);

        foreach (var incoming in execution.DedupedJobs)
        {
            JobPosting? stored = null;
            if (!string.IsNullOrWhiteSpace(incoming.ExternalId))
                byExternalId.TryGetValue(incoming.ExternalId, out stored);
            if (stored is null && !string.IsNullOrWhiteSpace(incoming.CanonicalKey))
                byCanonicalKey.TryGetValue(incoming.CanonicalKey, out stored);
            if (stored is null && !string.IsNullOrWhiteSpace(incoming.CanonicalUrl))
                byCanonicalUrl.TryGetValue(incoming.CanonicalUrl, out stored);

            if (stored is not null)
            {
                if (!touchedIds.Add(stored.Id))
                {
                    duplicatesSkipped++;
                    continue;
                }

                stored.Title = incoming.Title;
                stored.Company = incoming.Company;
                stored.Location = incoming.Location;
                stored.Url = incoming.Url;
                stored.CanonicalUrl = incoming.CanonicalUrl;
                stored.CanonicalKey = incoming.CanonicalKey;
                stored.Description = incoming.Description;
                stored.IsRemote = incoming.IsRemote;
                stored.WorkMode = incoming.WorkMode;
                stored.EmploymentType = incoming.EmploymentType;
                stored.ExperienceLevel = incoming.ExperienceLevel;
                stored.MinYearsExperience = incoming.MinYearsExperience;
                stored.CompensationText = incoming.CompensationText;
                stored.Skills = incoming.Skills;
                stored.PreferredSkills = incoming.PreferredSkills;
                stored.RequirementsJson = incoming.RequirementsJson;
                stored.LinkStatus = incoming.LinkStatus;
                stored.LastSeenAtUtc = now;
                stored.IsStale = false;

                if (!string.IsNullOrWhiteSpace(stored.ExternalId))
                    byExternalId[stored.ExternalId] = stored;
                if (!string.IsNullOrWhiteSpace(stored.CanonicalKey))
                    byCanonicalKey[stored.CanonicalKey] = stored;
                if (!string.IsNullOrWhiteSpace(stored.CanonicalUrl))
                    byCanonicalUrl[stored.CanonicalUrl] = stored;

                updated++;
                persistedJobs.Add(stored);
            }
            else
            {
                incoming.DiscoveredAtUtc = now;
                incoming.LastSeenAtUtc = now;
                incoming.IsStale = false;
                _db.JobPostings.Add(incoming);

                if (!string.IsNullOrWhiteSpace(incoming.ExternalId))
                    byExternalId.TryAdd(incoming.ExternalId, incoming);
                if (!string.IsNullOrWhiteSpace(incoming.CanonicalKey))
                    byCanonicalKey.TryAdd(incoming.CanonicalKey, incoming);
                if (!string.IsNullOrWhiteSpace(incoming.CanonicalUrl))
                    byCanonicalUrl.TryAdd(incoming.CanonicalUrl, incoming);

                added++;
                persistedJobs.Add(incoming);
            }
        }

        // Mark stale postings from successfully synced boards that were not seen within AutoMarkStaleAfterDays
        var settings = await _db.WorkspaceSettings.FirstOrDefaultAsync(x => x.Id == 1, ct);
        var staleAfterDays = settings is { AutoMarkStaleAfterDays: > 0 } ? settings.AutoMarkStaleAfterDays : 30;
        var staleCutoff = now.AddDays(-staleAfterDays);

        var succeededPrefixes = execution.Reports
            .Where(r => r.Succeeded)
            .Select(r => r.Provider.Equals("remotive", StringComparison.OrdinalIgnoreCase)
                ? "remotive:"
                : $"{r.Provider}:{r.BoardSlug}:")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var jobsMarkedStale = 0;
        if (succeededPrefixes.Count > 0)
        {
            foreach (var existing in existingJobs)
            {
                if (existing.IsStale || touchedIds.Contains(existing.Id))
                    continue;

                if (execution.RawExternalIdsSeen.Contains(existing.ExternalId))
                    continue;

                if (existing.LastSeenAtUtc < staleCutoff &&
                    succeededPrefixes.Any(prefix => existing.ExternalId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    existing.IsStale = true;
                    jobsMarkedStale++;
                }
            }
        }

        // Update synced saved JobSources
        foreach (var (savedSource, report) in execution.SyncedSavedSources)
        {
            savedSource.LastSyncedAtUtc = now;
            savedSource.LastSyncStatus = report.Succeeded ? "Succeeded" : "Failed";
            savedSource.LastError = ValidationHelpers.SanitizeOptionalBounded(report.ErrorMessage, 1000);
            savedSource.LastJobCount = report.FetchedCount;
        }

        var reports = execution.Reports;
        var succeededCount = reports.Count(r => r.Succeeded);
        var runStatus = reports.Count == 0
            ? "Completed"
            : succeededCount == reports.Count
                ? "Completed"
                : succeededCount > 0
                    ? "Partial"
                    : "Failed";

        var run = new DiscoveryRun
        {
            StartedAtUtc = startedAt,
            CompletedAtUtc = now,
            Status = runStatus,
            SourcesAttempted = reports.Count,
            JobsFetched = execution.TotalRawFetched,
            JobsAdded = added,
            JobsUpdated = updated,
            DuplicatesSkipped = duplicatesSkipped,
            JobsMarkedStale = jobsMarkedStale,
            ProviderReportsJson = JsonSerializer.Serialize(reports)
        };

        _db.DiscoveryRuns.Add(run);
        await _db.SaveChangesAsync(ct);

        var totalStored = await _db.JobPostings.CountAsync(ct);

        return new JobDiscoveryRunSummary(
            Run: run,
            Received: persistedJobs.Count,
            Added: added,
            Updated: updated,
            DuplicatesSkipped: duplicatesSkipped,
            JobsMarkedStale: jobsMarkedStale,
            TotalStored: totalStored,
            Reports: reports,
            Jobs: persistedJobs);
    }

    public async Task<(List<JobPosting> Items, int TotalCount)> SearchJobsAsync(
        string? query = null,
        string? location = null,
        bool? remote = null,
        string? workMode = null,
        string? source = null,
        string? employmentType = null,
        string? experienceLevel = null,
        bool? saved = null,
        bool includeDismissed = false,
        bool includeStale = false,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var jobsQuery = _db.JobPostings.AsNoTracking().AsQueryable();

        if (!includeDismissed)
            jobsQuery = jobsQuery.Where(x => !x.IsDismissed);

        if (!includeStale)
            jobsQuery = jobsQuery.Where(x => !x.IsStale);

        if (saved is not null)
            jobsQuery = jobsQuery.Where(x => x.IsSaved == saved.Value);

        if (remote is not null)
            jobsQuery = jobsQuery.Where(x => x.IsRemote == remote.Value);

        if (!string.IsNullOrWhiteSpace(workMode))
        {
            var wm = workMode.Trim().ToLowerInvariant();
            jobsQuery = jobsQuery.Where(x => x.WorkMode.ToLower() == wm);
        }

        if (!string.IsNullOrWhiteSpace(source))
        {
            var src = source.Trim().ToLowerInvariant();
            jobsQuery = jobsQuery.Where(x => x.Source.ToLower() == src);
        }

        if (!string.IsNullOrWhiteSpace(employmentType))
        {
            var emp = employmentType.Trim().ToLowerInvariant();
            jobsQuery = jobsQuery.Where(x => x.EmploymentType.ToLower() == emp);
        }

        if (!string.IsNullOrWhiteSpace(experienceLevel))
        {
            var exp = experienceLevel.Trim().ToLowerInvariant();
            jobsQuery = jobsQuery.Where(x => x.ExperienceLevel.ToLower() == exp);
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            var loc = location.Trim().ToLowerInvariant();
            if (loc == "remote")
                jobsQuery = jobsQuery.Where(x => x.IsRemote || x.WorkMode.ToLower() == "remote" || x.Location.ToLower().Contains("remote"));
            else
                jobsQuery = jobsQuery.Where(x => x.Location.ToLower().Contains(loc));
        }

        jobsQuery = jobsQuery
            .OrderByDescending(x => x.LastSeenAtUtc)
            .ThenByDescending(x => x.DiscoveredAtUtc);

        if (string.IsNullOrWhiteSpace(query))
        {
            var total = await jobsQuery.CountAsync(ct);
            var items = await jobsQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);
            return (items, total);
        }

        // Apply free-text search in memory after structured SQL filtering so Skills text[] arrays match reliably across PostgreSQL and InMemory
        var candidates = await jobsQuery.ToListAsync(ct);
        var trimmedQuery = query.Trim();
        var filtered = candidates
            .Where(j => MatchesKeywords(j, trimmedQuery))
            .ToList();

        var paged = filtered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return (paged, filtered.Count);
    }

    public async Task<JobPosting?> GetJobByIdAsync(Guid id, CancellationToken ct = default) =>
        await _db.JobPostings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task<List<DiscoveryRun>> GetDiscoveryRunsAsync(int limit = 20, CancellationToken ct = default)
    {
        var bounded = Math.Clamp(limit, 1, 100);
        return await _db.DiscoveryRuns
            .AsNoTracking()
            .OrderByDescending(x => x.StartedAtUtc)
            .Take(bounded)
            .ToListAsync(ct);
    }

    public async Task<JobPosting?> SaveJobAsync(Guid id, CancellationToken ct = default)
    {
        var job = await _db.JobPostings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (job is null) return null;

        if (!job.IsSaved)
        {
            job.IsSaved = true;
            job.SavedAtUtc = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        return job;
    }

    public async Task<JobPosting?> UnsaveJobAsync(Guid id, CancellationToken ct = default)
    {
        var job = await _db.JobPostings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (job is null) return null;

        job.IsSaved = false;
        job.SavedAtUtc = null;
        await _db.SaveChangesAsync(ct);
        return job;
    }

    public async Task<JobPosting?> DismissJobAsync(Guid id, string? reason, CancellationToken ct = default)
    {
        var job = await _db.JobPostings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (job is null) return null;

        job.IsDismissed = true;
        job.DismissReason = ValidationHelpers.SanitizeOptionalBounded(reason, 300);
        job.DismissedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return job;
    }

    public async Task<JobPosting?> RestoreJobAsync(Guid id, CancellationToken ct = default)
    {
        var job = await _db.JobPostings.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (job is null) return null;

        job.IsDismissed = false;
        job.DismissReason = null;
        job.DismissedAtUtc = null;
        await _db.SaveChangesAsync(ct);
        return job;
    }

    private sealed record DiscoveryExecutionResult(
        List<JobPosting> DedupedJobs,
        List<ProviderSyncReport> Reports,
        List<(JobSource Source, ProviderSyncReport Report)> SyncedSavedSources,
        HashSet<string> RawExternalIdsSeen,
        int TotalRawFetched,
        int WithinBatchDuplicatesSkipped);

    private sealed record SourceInvocation(
        IJobSourceProvider Provider,
        JobSource Source,
        JobSource? SavedEntity);

    private async Task<DiscoveryExecutionResult> ExecuteDiscoveryFetchAsync(
        JobDiscoveryRequest request,
        List<JobSource> savedSources,
        CancellationToken ct)
    {
        var invocations = BuildSourceInvocations(request, savedSources);
        var reports = new List<ProviderSyncReport>(invocations.Count);
        var syncedSaved = new List<(JobSource Source, ProviderSyncReport Report)>();
        var rawExternalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenExternalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenCanonicalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenCanonicalUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deduped = new List<JobPosting>();
        var totalRawFetched = 0;
        var duplicatesSkipped = 0;

        var http = _httpClientFactory.CreateClient("jobs");

        for (var i = 0; i < invocations.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            if (i > 0)
                await Task.Delay(100, ct);

            var inv = invocations[i];
            if (inv.Provider.RequiresSlug && !IsValidSlug(inv.Source.BoardSlug))
            {
                var invalidReport = new ProviderSyncReport(
                    inv.Provider.ProviderKey,
                    inv.Source.BoardSlug,
                    false,
                    0,
                    "Invalid board slug format.");
                reports.Add(invalidReport);
                if (inv.SavedEntity is not null)
                    syncedSaved.Add((inv.SavedEntity, invalidReport));
                continue;
            }

            ProviderFetchResult fetchResult;
            try
            {
                fetchResult = await inv.Provider.FetchAsync(inv.Source, http, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Provider {Provider}/{Slug} threw an unexpected exception.", inv.Provider.ProviderKey, inv.Source.BoardSlug);
                fetchResult = JobProviderHelpers.FailureResult(
                    inv.Provider.ProviderKey,
                    inv.Source.BoardSlug,
                    $"Unexpected provider failure: {ValidationHelpers.SanitizeBounded(ex.Message, 200)}");
            }

            reports.Add(fetchResult.Report);
            if (inv.SavedEntity is not null)
                syncedSaved.Add((inv.SavedEntity, fetchResult.Report));

            totalRawFetched += fetchResult.Jobs.Count;

            foreach (var job in fetchResult.Jobs)
            {
                if (!string.IsNullOrWhiteSpace(job.ExternalId))
                    rawExternalIds.Add(job.ExternalId);

                NormalizeJobCanonicalFields(job);

                if (!string.IsNullOrWhiteSpace(inv.Source.DefaultKeywords) &&
                    !inv.Provider.ProviderKey.Equals("remotive", StringComparison.OrdinalIgnoreCase) &&
                    !MatchesKeywords(job, inv.Source.DefaultKeywords))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(request.Keywords) && !MatchesKeywords(job, request.Keywords))
                    continue;

                if (!string.IsNullOrWhiteSpace(request.Location) && !MatchesLocation(job, request.Location))
                    continue;

                if (request.RemoteOnly == true &&
                    !job.IsRemote &&
                    !job.WorkMode.Equals("Remote", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var isDupExternal = !string.IsNullOrWhiteSpace(job.ExternalId) && !seenExternalIds.Add(job.ExternalId);
                var isDupCanonical = !string.IsNullOrWhiteSpace(job.CanonicalKey) && !seenCanonicalKeys.Add(job.CanonicalKey);
                var isDupUrl = !string.IsNullOrWhiteSpace(job.CanonicalUrl) && !seenCanonicalUrls.Add(job.CanonicalUrl);
                if (isDupExternal || isDupCanonical || isDupUrl)
                {
                    duplicatesSkipped++;
                    continue;
                }

                deduped.Add(job);
            }
        }

        return new DiscoveryExecutionResult(
            DedupedJobs: deduped,
            Reports: reports,
            SyncedSavedSources: syncedSaved,
            RawExternalIdsSeen: rawExternalIds,
            TotalRawFetched: totalRawFetched,
            WithinBatchDuplicatesSkipped: duplicatesSkipped);
    }

    private List<SourceInvocation> BuildSourceInvocations(JobDiscoveryRequest request, List<JobSource> savedSources)
    {
        var result = new List<SourceInvocation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddBoard(string providerKey, string rawSlug, string? keywordsOverride = null)
        {
            if (!_providers.TryGetValue(providerKey, out var provider))
                return;

            var slug = provider.RequiresSlug ? rawSlug.Trim() : (string.IsNullOrWhiteSpace(rawSlug) ? "global" : rawSlug.Trim());
            if (provider.RequiresSlug && string.IsNullOrWhiteSpace(slug))
                return;

            var key = $"{providerKey}:{slug}";
            if (!seen.Add(key))
                return;

            var matchingSaved = savedSources.FirstOrDefault(s =>
                s.Provider.Equals(providerKey, StringComparison.OrdinalIgnoreCase) &&
                s.BoardSlug.Equals(slug, StringComparison.OrdinalIgnoreCase));

            var defaultKeywords = !string.IsNullOrWhiteSpace(keywordsOverride)
                ? keywordsOverride
                : matchingSaved?.DefaultKeywords;
            var searchLocation = providerKey is "adzuna" or "jooble"
                ? (string.IsNullOrWhiteSpace(request.Location) ? "India" : request.Location.Trim())
                : null;

            var source = matchingSaved is not null
                ? new JobSource
                {
                    Id = matchingSaved.Id,
                    Provider = matchingSaved.Provider,
                    BoardSlug = matchingSaved.BoardSlug,
                    DisplayName = matchingSaved.DisplayName,
                    Enabled = matchingSaved.Enabled,
                    DefaultKeywords = defaultKeywords,
                    SearchLocation = searchLocation
                }
                : new JobSource
                {
                    Provider = providerKey,
                    BoardSlug = slug,
                    DisplayName = provider.RequiresSlug ? JobProviderHelpers.FormatSlugAsCompany(slug) : $"{providerKey} India Jobs",
                    Enabled = true,
                    DefaultKeywords = defaultKeywords,
                    SearchLocation = searchLocation
                };

            result.Add(new SourceInvocation(provider, source, matchingSaved));
        }

        if (request.GreenhouseBoards is not null)
        {
            foreach (var board in request.GreenhouseBoards.Where(b => !string.IsNullOrWhiteSpace(b)))
                AddBoard("greenhouse", board);
        }

        if (request.LeverBoards is not null)
        {
            foreach (var board in request.LeverBoards.Where(b => !string.IsNullOrWhiteSpace(b)))
                AddBoard("lever", board);
        }

        if (request.AshbyBoards is not null)
        {
            foreach (var board in request.AshbyBoards.Where(b => !string.IsNullOrWhiteSpace(b)))
                AddBoard("ashby", board);
        }

        if (request.SmartRecruitersBoards is not null)
        {
            foreach (var board in request.SmartRecruitersBoards.Where(b => !string.IsNullOrWhiteSpace(b)))
                AddBoard("smartrecruiters", board);
        }

        if (request.IncludeRemotive)
            AddBoard("remotive", "global", ValidationHelpers.SanitizeOptionalBounded(request.Keywords, 300));

        if (request.IncludeAdzuna)
            AddBoard("adzuna", "india", ValidationHelpers.SanitizeOptionalBounded(request.Keywords, 300));

        if (request.IncludeJooble)
            AddBoard("jooble", "india", ValidationHelpers.SanitizeOptionalBounded(request.Keywords, 300));

        var hasExplicitBoards = result.Count > 0;
        if (request.UseSavedSources || !hasExplicitBoards)
        {
            foreach (var saved in savedSources.Where(s => s.Enabled))
            {
                if (!_providers.TryGetValue(saved.Provider, out var provider))
                    continue;
                var key = $"{saved.Provider.ToLowerInvariant()}:{saved.BoardSlug}";
                if (!seen.Add(key))
                    continue;
                var scopedSource = new JobSource
                {
                    Id = saved.Id,
                    Provider = saved.Provider,
                    BoardSlug = saved.BoardSlug,
                    DisplayName = saved.DisplayName,
                    Enabled = saved.Enabled,
                    DefaultKeywords = !string.IsNullOrWhiteSpace(request.Keywords) ? request.Keywords : saved.DefaultKeywords,
                    SearchLocation = saved.Provider is "adzuna" or "jooble"
                        ? (string.IsNullOrWhiteSpace(request.Location) ? "India" : request.Location.Trim())
                        : null
                };
                result.Add(new SourceInvocation(provider, scopedSource, saved));
            }
        }

        return result;
    }

    private static void NormalizeJobCanonicalFields(JobPosting job)
    {
        if (!string.IsNullOrWhiteSpace(job.Url) && !ValidationHelpers.IsSafeHttpUrl(job.Url, allowLocalhost: false))
        {
            job.Url = "";
            job.CanonicalUrl = "";
            job.LinkStatus = "Broken";
        }
        else if (string.IsNullOrWhiteSpace(job.Url))
        {
            job.CanonicalUrl = "";
            if (string.IsNullOrWhiteSpace(job.LinkStatus) || job.LinkStatus == "Valid")
                job.LinkStatus = "Unverified";
        }
        else if (string.IsNullOrWhiteSpace(job.CanonicalUrl))
        {
            job.CanonicalUrl = JobProviderHelpers.ComputeCanonicalUrl(job.Url);
        }

        if (string.IsNullOrWhiteSpace(job.CanonicalKey))
            job.CanonicalKey = JobProviderHelpers.ComputeCanonicalKey(job.Company, job.Title, job.CanonicalUrl, job.ExternalId);
    }

    private static bool MatchesKeywords(JobPosting job, string keywords)
    {
        var clauses = keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (clauses.Length == 0) return true;

        var searchableText = $"{job.Title}\n{job.Company}\n{job.Location}\n{job.Description}";
        foreach (var clause in clauses)
        {
            var tokens = clause.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length == 0) continue;

            var allTokensMatch = tokens.All(token =>
                searchableText.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                job.Skills.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                job.PreferredSkills.Any(s => s.Contains(token, StringComparison.OrdinalIgnoreCase)));

            if (allTokensMatch) return true;
        }

        return false;
    }

    private static bool MatchesLocation(JobPosting job, string locationFilter)
    {
        var loc = locationFilter.Trim();
        if (loc.Equals("remote", StringComparison.OrdinalIgnoreCase))
        {
            return job.IsRemote ||
                   job.WorkMode.Equals("Remote", StringComparison.OrdinalIgnoreCase) ||
                   job.Location.Contains("remote", StringComparison.OrdinalIgnoreCase);
        }

        return job.Location.Contains(loc, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("^[a-zA-Z0-9_-]{1,80}$")]
    private static partial Regex ValidSlugRegex();
}
