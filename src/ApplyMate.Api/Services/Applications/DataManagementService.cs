using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record WorkspaceSettingsDto(
    int Id,
    MatchingPreferencesDto MatchingWeights,
    IReadOnlyDictionary<string, string[]> AllowedStageTransitions,
    int RetentionDays,
    int AutoMarkStaleAfterDays,
    bool PreferInteractionsApi,
    DateTime UpdatedAtUtc);

public sealed record ResumeBackupMetadataDto(
    Guid Id,
    string FileName,
    string ContentType,
    int SizeBytes,
    string ExtractedText,
    DateTime UploadedAtUtc,
    string VersionLabel,
    string? TargetRole,
    bool IsPrimary,
    string ParseStatus,
    string ParseSource,
    string? ParseWarning,
    string ParsedProfileJson,
    string FileSha256,
    string? FileContentBase64 = null);

public sealed record WorkspaceBackupDto(
    string SchemaVersion,
    DateTime ExportedAtUtc,
    CandidateProfile? CandidateProfile,
    List<CandidateSuggestion> CandidateSuggestions,
    List<ResumeBackupMetadataDto> Resumes,
    List<TailoredResume> TailoredResumes,
    List<JobSource> JobSources,
    List<JobPosting> JobPostings,
    List<JobApplication> JobApplications,
    List<ApplicationEvent> ApplicationEvents,
    List<FollowUpTask> FollowUpTasks,
    List<InterviewPrepItem> InterviewPrepItems,
    WorkspaceSettings? WorkspaceSettings);

public sealed record WorkspaceImportResultDto(
    bool Imported,
    bool ProfileUpdated,
    bool SettingsUpdated,
    int JobSourcesUpserted,
    int ResumesUpserted,
    int JobPostingsUpserted,
    int TailoredResumesUpserted,
    int ApplicationsUpserted,
    int EventsUpserted,
    int TasksUpserted,
    int InterviewPrepItemsUpserted,
    int SuggestionsUpserted);

public sealed record RetentionCleanupResultDto(
    int JobsMarkedStale,
    int JobPostingsDeleted,
    int AiUsageLogsDeleted,
    DateTime RetentionCutoffUtc);

public sealed record WorkspaceResetResultDto(
    bool ResetCompleted,
    int DeletedFilesCount,
    DateTime ResetAtUtc);

public sealed class DataManagementService(
    AppDbContext db,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<DataManagementService> logger)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private string ResolveResumeStorageRoot() =>
        configuration["Storage:ResumePath"] ?? Path.Combine(environment.ContentRootPath, "data", "resumes");

    public async Task<WorkspaceSettingsDto> GetSettingsAsync(CancellationToken ct)
    {
        var settings = await EnsureSettingsRowAsync(ct);
        return ToDto(settings);
    }

    public async Task<WorkspaceSettingsDto> UpdateSettingsAsync(UpdateWorkspaceSettingsRequest req, CancellationToken ct)
    {
        var settings = await EnsureSettingsRowAsync(ct);

        if (req.MatchingWeights is not null)
        {
            ValidateMatchingWeights(req.MatchingWeights);
            settings.MatchingWeightsJson = JsonSerializer.Serialize(req.MatchingWeights, CaseInsensitiveJsonOptions);
        }

        if (req.AllowedStageTransitions is not null)
        {
            var normalized = ValidateAndNormalizeTransitions(req.AllowedStageTransitions);
            settings.AllowedStageTransitionsJson = JsonSerializer.Serialize(normalized, CaseInsensitiveJsonOptions);
        }

        if (req.RetentionDays is not null)
        {
            if (req.RetentionDays.Value is < 1 or > 3650)
                throw new ArgumentException("RetentionDays must be between 1 and 3650.");
            settings.RetentionDays = req.RetentionDays.Value;
        }

        if (req.AutoMarkStaleAfterDays is not null)
        {
            if (req.AutoMarkStaleAfterDays.Value is < 1 or > 365)
                throw new ArgumentException("AutoMarkStaleAfterDays must be between 1 and 365.");
            settings.AutoMarkStaleAfterDays = req.AutoMarkStaleAfterDays.Value;
        }

        if (req.PreferInteractionsApi is not null)
            settings.PreferInteractionsApi = req.PreferInteractionsApi.Value;

        settings.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        return ToDto(settings);
    }

    public async Task<WorkspaceBackupDto> ExportWorkspaceBackupAsync(CancellationToken ct)
    {
        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        var suggestions = await db.CandidateSuggestions.AsNoTracking().ToListAsync(ct);
        var resumeEntities = await db.ResumeDocuments
            .AsNoTracking()
            .OrderByDescending(x => x.UploadedAtUtc)
            .ToListAsync(ct);
        var resumes = new List<ResumeBackupMetadataDto>(resumeEntities.Count);
        long totalResumeBytes = 0;
        var resumeRoot = ResolveResumeStorageRoot();

        foreach (var resume in resumeEntities)
        {
            var safePath = ValidationHelpers.EnsureSafePathInsideRoot(resumeRoot, resume.StoragePath);
            if (!File.Exists(safePath))
                throw new InvalidOperationException($"Resume '{resume.FileName}' is missing from storage. Re-upload it before exporting a portable backup.");

            var fileBytes = await File.ReadAllBytesAsync(safePath, ct);
            totalResumeBytes += fileBytes.Length;
            if (totalResumeBytes > 60L * 1024 * 1024)
                throw new InvalidOperationException("Resume attachments exceed the 60 MB portable-backup limit. Export a PostgreSQL and resume-volume backup instead.");

            var actualHash = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
            if (fileBytes.Length != resume.SizeBytes ||
                !string.Equals(actualHash, resume.FileSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Resume '{resume.FileName}' failed its size or SHA-256 integrity check. Repair or re-upload it before exporting.");
            }

            resumes.Add(new ResumeBackupMetadataDto(
                resume.Id, resume.FileName, resume.ContentType, resume.SizeBytes,
                resume.ExtractedText, resume.UploadedAtUtc, resume.VersionLabel,
                resume.TargetRole, resume.IsPrimary, resume.ParseStatus, resume.ParseSource,
                resume.ParseWarning, resume.ParsedProfileJson, resume.FileSha256,
                Convert.ToBase64String(fileBytes)));
        }

        var tailoredResumes = await db.TailoredResumes.AsNoTracking().ToListAsync(ct);
        var jobSources = await db.JobSources.AsNoTracking().ToListAsync(ct);
        var jobPostings = await db.JobPostings.AsNoTracking().ToListAsync(ct);
        var jobApplications = await db.JobApplications.AsNoTracking().ToListAsync(ct);
        var events = await db.ApplicationEvents.AsNoTracking().ToListAsync(ct);
        var tasks = await db.FollowUpTasks.AsNoTracking().ToListAsync(ct);
        var interviewPrep = await db.InterviewPrepItems.AsNoTracking().ToListAsync(ct);
        var settings = await db.WorkspaceSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);

        return new WorkspaceBackupDto(
            SchemaVersion: "1.1",
            ExportedAtUtc: DateTime.UtcNow,
            CandidateProfile: profile,
            CandidateSuggestions: suggestions,
            Resumes: resumes,
            TailoredResumes: tailoredResumes,
            JobSources: jobSources,
            JobPostings: jobPostings,
            JobApplications: jobApplications,
            ApplicationEvents: events,
            FollowUpTasks: tasks,
            InterviewPrepItems: interviewPrep,
            WorkspaceSettings: settings);
    }

    public async Task<ExportFileResult> ExportWorkspaceBackupFileAsync(CancellationToken ct)
    {
        var snapshot = await ExportWorkspaceBackupAsync(ct);
        var json = JsonSerializer.Serialize(snapshot, WebJsonOptions);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return new ExportFileResult(
            Encoding.UTF8.GetBytes(json),
            "application/json",
            $"applymate-backup-{stamp}.json");
    }

    public async Task<WorkspaceImportResultDto> ImportWorkspaceBackupAsync(JsonElement backupRoot, CancellationToken ct)
    {
        if (backupRoot.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Backup payload must be a JSON object.");

        var schemaVersion = "1.0";
        if (TryGetPropertyIgnoreCase(backupRoot, "schemaVersion", out var schemaEl) &&
            schemaEl.ValueKind == JsonValueKind.String)
        {
            var version = schemaEl.GetString()?.Trim();
            if (!string.IsNullOrEmpty(version))
            {
                if (version is not ("1.0" or "1.1"))
                    throw new ArgumentException($"Unsupported backup schemaVersion '{version}'. Expected '1.0' or '1.1'.");
                schemaVersion = version;
            }
        }

        string[] knownSections =
        [
            "candidateProfile", "workspaceSettings", "jobSources", "resumes", "jobPostings",
            "tailoredResumes", "jobApplications", "applicationEvents", "followUpTasks",
            "interviewPrepItems", "candidateSuggestions"
        ];

        var hasAnySection = knownSections.Any(name => TryGetPropertyIgnoreCase(backupRoot, name, out _));
        if (!hasAnySection)
            throw new ArgumentException("Backup payload does not contain any recognized workspace sections.");

        var result = await ExecuteInTransactionIfRelationalAsync(async () =>
        {
            var profileUpdated = false;
            var settingsUpdated = false;
            var jobSourcesUpserted = 0;
            var resumesUpserted = 0;
            var jobPostingsUpserted = 0;
            var tailoredResumesUpserted = 0;
            var applicationsUpserted = 0;
            var eventsUpserted = 0;
            var tasksUpserted = 0;
            var prepItemsUpserted = 0;
            var suggestionsUpserted = 0;

            var idMap = new Dictionary<Guid, Guid>();
            var currentWorkspaceId = db.CurrentWorkspaceId;

            if (TryGetPropertyIgnoreCase(backupRoot, "candidateProfile", out var profileEl) &&
                profileEl.ValueKind == JsonValueKind.Object)
            {
                var imported = DeserializeSection<CandidateProfile>(profileEl, "candidateProfile");
                await UpsertCandidateProfileAsync(imported, ct);
                profileUpdated = true;
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "workspaceSettings", out var settingsEl) &&
                settingsEl.ValueKind == JsonValueKind.Object)
            {
                var imported = DeserializeSection<WorkspaceSettings>(settingsEl, "workspaceSettings");
                await UpsertWorkspaceSettingsAsync(imported, ct);
                settingsUpdated = true;
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "jobSources", out var sourcesEl) &&
                sourcesEl.ValueKind == JsonValueKind.Array)
            {
                var sources = DeserializeSection<List<JobSource>>(sourcesEl, "jobSources");
                var foreignIds = await db.JobSources.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                jobSourcesUpserted = await UpsertJobSourcesAsync(sources, foreignIds, idMap, ct);
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "resumes", out var resumesEl) &&
                resumesEl.ValueKind == JsonValueKind.Array)
            {
                var resumes = DeserializeSection<List<ResumeBackupMetadataDto>>(resumesEl, "resumes");
                var foreignIds = await db.ResumeDocuments.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                resumesUpserted = await UpsertResumesAsync(resumes, foreignIds, idMap, requireFileContent: schemaVersion == "1.1", ct);
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "jobPostings", out var jobsEl) &&
                jobsEl.ValueKind == JsonValueKind.Array)
            {
                var jobs = DeserializeSection<List<JobPosting>>(jobsEl, "jobPostings");
                var foreignIds = await db.JobPostings.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                jobPostingsUpserted = await UpsertJobPostingsAsync(jobs, foreignIds, idMap, ct);
            }

            await db.SaveChangesAsync(ct);

            var knownJobIds = await db.JobPostings.Select(x => x.Id).ToHashSetAsync(ct);
            var knownResumeIds = await db.ResumeDocuments.Select(x => x.Id).ToHashSetAsync(ct);

            if (TryGetPropertyIgnoreCase(backupRoot, "tailoredResumes", out var tailoredEl) &&
                tailoredEl.ValueKind == JsonValueKind.Array)
            {
                var tailored = DeserializeSection<List<TailoredResume>>(tailoredEl, "tailoredResumes");
                var foreignIds = await db.TailoredResumes.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                tailoredResumesUpserted = await UpsertTailoredResumesAsync(tailored, knownJobIds, knownResumeIds, foreignIds, idMap, ct);
                await db.SaveChangesAsync(ct);
            }

            var knownTailoredIds = await db.TailoredResumes.Select(x => x.Id).ToHashSetAsync(ct);

            if (TryGetPropertyIgnoreCase(backupRoot, "jobApplications", out var appsEl) &&
                appsEl.ValueKind == JsonValueKind.Array)
            {
                var apps = DeserializeSection<List<JobApplication>>(appsEl, "jobApplications");
                var foreignIds = await db.JobApplications.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                applicationsUpserted = await UpsertJobApplicationsAsync(apps, knownJobIds, knownResumeIds, knownTailoredIds, foreignIds, idMap, ct);
                await db.SaveChangesAsync(ct);
            }

            var knownAppIds = await db.JobApplications.Select(x => x.Id).ToHashSetAsync(ct);

            if (TryGetPropertyIgnoreCase(backupRoot, "applicationEvents", out var eventsEl) &&
                eventsEl.ValueKind == JsonValueKind.Array)
            {
                var events = DeserializeSection<List<ApplicationEvent>>(eventsEl, "applicationEvents");
                var foreignIds = await db.ApplicationEvents.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                eventsUpserted = await UpsertApplicationEventsAsync(events, knownAppIds, foreignIds, idMap, ct);
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "followUpTasks", out var tasksEl) &&
                tasksEl.ValueKind == JsonValueKind.Array)
            {
                var tasks = DeserializeSection<List<FollowUpTask>>(tasksEl, "followUpTasks");
                var foreignIds = await db.FollowUpTasks.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                tasksUpserted = await UpsertFollowUpTasksAsync(tasks, knownAppIds, foreignIds, idMap, ct);
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "interviewPrepItems", out var prepEl) &&
                prepEl.ValueKind == JsonValueKind.Array)
            {
                var prepItems = DeserializeSection<List<InterviewPrepItem>>(prepEl, "interviewPrepItems");
                var foreignIds = await db.InterviewPrepItems.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                prepItemsUpserted = await UpsertInterviewPrepItemsAsync(prepItems, knownAppIds, knownJobIds, foreignIds, idMap, ct);
            }

            if (TryGetPropertyIgnoreCase(backupRoot, "candidateSuggestions", out var suggEl) &&
                suggEl.ValueKind == JsonValueKind.Array)
            {
                var suggestions = DeserializeSection<List<CandidateSuggestion>>(suggEl, "candidateSuggestions");
                var foreignIds = await db.CandidateSuggestions.IgnoreQueryFilters()
                    .Where(x => x.WorkspaceId != currentWorkspaceId)
                    .Select(x => x.Id)
                    .ToHashSetAsync(ct);
                suggestionsUpserted = await UpsertCandidateSuggestionsAsync(suggestions, knownResumeIds, foreignIds, idMap, ct);
            }

            await db.SaveChangesAsync(ct);

            return new WorkspaceImportResultDto(
                Imported: true,
                ProfileUpdated: profileUpdated,
                SettingsUpdated: settingsUpdated,
                JobSourcesUpserted: jobSourcesUpserted,
                ResumesUpserted: resumesUpserted,
                JobPostingsUpserted: jobPostingsUpserted,
                TailoredResumesUpserted: tailoredResumesUpserted,
                ApplicationsUpserted: applicationsUpserted,
                EventsUpserted: eventsUpserted,
                TasksUpserted: tasksUpserted,
                InterviewPrepItemsUpserted: prepItemsUpserted,
                SuggestionsUpserted: suggestionsUpserted);
        }, ct);

        return result;
    }

    public async Task<RetentionCleanupResultDto> RunRetentionCleanupAsync(CancellationToken ct)
    {
        var settings = await EnsureSettingsRowAsync(ct);
        var now = DateTime.UtcNow;
        var retentionDays = Math.Clamp(settings.RetentionDays, 1, 3650);
        var staleDays = Math.Clamp(settings.AutoMarkStaleAfterDays, 1, 365);

        var retentionCutoff = now.AddDays(-retentionDays);
        var staleCutoff = now.AddDays(-staleDays);

        var appliedJobIds = await db.JobApplications
            .AsNoTracking()
            .Select(x => x.JobPostingId)
            .ToHashSetAsync(ct);

        var staleToMark = await db.JobPostings
            .Where(j => !j.IsStale && j.LastSeenAtUtc < staleCutoff)
            .ToListAsync(ct);

        foreach (var job in staleToMark)
            job.IsStale = true;

        var jobsToDelete = await db.JobPostings
            .Where(j =>
                !j.IsSaved &&
                !j.IsDismissed &&
                !appliedJobIds.Contains(j.Id) &&
                j.LastSeenAtUtc < retentionCutoff &&
                j.DiscoveredAtUtc < retentionCutoff)
            .ToListAsync(ct);

        var logsToDelete = await db.AiUsageLogs
            .Where(l => l.CreatedAtUtc < retentionCutoff)
            .ToListAsync(ct);

        db.JobPostings.RemoveRange(jobsToDelete);
        db.AiUsageLogs.RemoveRange(logsToDelete);

        await db.SaveChangesAsync(ct);

        return new RetentionCleanupResultDto(
            JobsMarkedStale: staleToMark.Count,
            JobPostingsDeleted: jobsToDelete.Count,
            AiUsageLogsDeleted: logsToDelete.Count,
            RetentionCutoffUtc: retentionCutoff);
    }

    public Task<WorkspaceResetResultDto> ResetWorkspaceAsync(ConfirmResetRequest req, CancellationToken ct) =>
        ResetWorkspaceAsync(req, ResolveResumeStorageRoot(), ct);

    public async Task<WorkspaceResetResultDto> ResetWorkspaceAsync(
        ConfirmResetRequest req,
        string resumeStorageRoot,
        CancellationToken ct)
    {
        if (!req.Confirm || !string.Equals(req.ConfirmationPhrase, "DELETE ALL LOCAL DATA", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Reset requires confirm=true and confirmationPhrase='DELETE ALL LOCAL DATA'.");
        }

        if (string.IsNullOrWhiteSpace(resumeStorageRoot))
            throw new ArgumentException("Resume storage root is required.");

        var deletedFiles = await ExecuteInTransactionIfRelationalAsync(
            () => PurgeCurrentWorkspaceInternalAsync(resumeStorageRoot, reseedDefaults: true, ct),
            ct);

        return new WorkspaceResetResultDto(
            ResetCompleted: true,
            DeletedFilesCount: deletedFiles,
            ResetAtUtc: DateTime.UtcNow);
    }

    internal async Task<int> PurgeCurrentWorkspaceInternalAsync(
        string? resumeStorageRoot,
        bool reseedDefaults,
        CancellationToken ct)
    {
        var storageRoot = string.IsNullOrWhiteSpace(resumeStorageRoot)
            ? ResolveResumeStorageRoot()
            : resumeStorageRoot;

        var candidateFiles = new HashSet<string>(StringComparer.Ordinal);
        var storedPaths = await db.ResumeDocuments
            .AsNoTracking()
            .Where(r => !string.IsNullOrWhiteSpace(r.StoragePath))
            .Select(r => r.StoragePath)
            .ToListAsync(ct);

        foreach (var storedPath in storedPaths)
        {
            try
            {
                var safePath = ValidationHelpers.EnsureSafePathInsideRoot(storageRoot, storedPath);
                candidateFiles.Add(safePath);
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning(ex, "Skipped deleting resume path outside configured storage root.");
            }
        }

        var workspaceDir = ValidationHelpers.EnsureSafePathInsideRoot(
            storageRoot,
            Path.Combine(storageRoot, db.CurrentWorkspaceId.ToString("N")));

        if (Directory.Exists(workspaceDir))
        {
            foreach (var file in Directory.EnumerateFiles(workspaceDir, "*", SearchOption.TopDirectoryOnly))
            {
                var safePath = ValidationHelpers.EnsureSafePathInsideRoot(storageRoot, file);
                candidateFiles.Add(safePath);
            }
        }

        db.InterviewPrepItems.RemoveRange(await db.InterviewPrepItems.ToListAsync(ct));
        db.FollowUpTasks.RemoveRange(await db.FollowUpTasks.ToListAsync(ct));
        db.ApplicationEvents.RemoveRange(await db.ApplicationEvents.ToListAsync(ct));
        db.JobApplications.RemoveRange(await db.JobApplications.ToListAsync(ct));
        db.TailoredResumes.RemoveRange(await db.TailoredResumes.ToListAsync(ct));
        db.CandidateSuggestions.RemoveRange(await db.CandidateSuggestions.ToListAsync(ct));
        db.ResumeDocuments.RemoveRange(await db.ResumeDocuments.ToListAsync(ct));
        db.JobPostings.RemoveRange(await db.JobPostings.ToListAsync(ct));
        db.JobSources.RemoveRange(await db.JobSources.ToListAsync(ct));
        db.DiscoveryRuns.RemoveRange(await db.DiscoveryRuns.ToListAsync(ct));
        db.AiUsageLogs.RemoveRange(await db.AiUsageLogs.ToListAsync(ct));
        db.CandidateProfiles.RemoveRange(await db.CandidateProfiles.ToListAsync(ct));
        db.WorkspaceSettings.RemoveRange(await db.WorkspaceSettings.ToListAsync(ct));

        await db.SaveChangesAsync(ct);

        if (reseedDefaults)
            await DatabaseStartupService.SeedWorkspaceDefaultsAsync(db, db.CurrentWorkspaceId, ct);

        var deletedFiles = 0;
        foreach (var safeFile in candidateFiles)
        {
            if (!File.Exists(safeFile)) continue;
            File.Delete(safeFile);
            deletedFiles++;
        }

        if (Directory.Exists(workspaceDir) && !Directory.EnumerateFileSystemEntries(workspaceDir).Any())
            Directory.Delete(workspaceDir);

        return deletedFiles;
    }

    private async Task<T> ExecuteInTransactionIfRelationalAsync<T>(
        Func<Task<T>> action,
        CancellationToken ct)
    {
        if (!db.Database.IsRelational())
            return await action();

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var result = await action();
            await transaction.CommitAsync(ct);
            return result;
        });
    }

    private async Task<WorkspaceSettings> EnsureSettingsRowAsync(CancellationToken ct)
    {
        var settings = await db.WorkspaceSettings.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (settings is not null)
            return settings;

        settings = new WorkspaceSettings
        {
            Id = 1,
            WorkspaceId = db.CurrentWorkspaceId,
            AllowedStageTransitionsJson = JsonSerializer.Serialize(ApplicationStages.DefaultTransitions, CaseInsensitiveJsonOptions),
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.WorkspaceSettings.Add(settings);
        await db.SaveChangesAsync(ct);
        return settings;
    }

    private static WorkspaceSettingsDto ToDto(WorkspaceSettings settings)
    {
        var weights = ParseMatchingWeights(settings.MatchingWeightsJson);
        var transitions = ApplicationService.ParseTransitions(settings.AllowedStageTransitionsJson);
        return new WorkspaceSettingsDto(
            settings.Id,
            weights,
            transitions,
            settings.RetentionDays,
            settings.AutoMarkStaleAfterDays,
            settings.PreferInteractionsApi,
            settings.UpdatedAtUtc);
    }

    private static MatchingPreferencesDto ParseMatchingWeights(string? json)
    {
        var fallback = new MatchingPreferencesDto(45, 15, 15, 10, 5, 5, 5, 0);
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try
        {
            return JsonSerializer.Deserialize<MatchingPreferencesDto>(json, CaseInsensitiveJsonOptions) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static void ValidateMatchingWeights(MatchingPreferencesDto weights)
    {
        int[] values =
        [
            weights.RequiredSkillWeight,
            weights.PreferredSkillWeight,
            weights.ExperienceWeight,
            weights.TitleWeight,
            weights.LocationWeight,
            weights.RemoteWeight,
            weights.EmploymentTypeWeight
        ];

        if (values.Any(v => v < 0 || v > 100))
            throw new ArgumentException("All matching weights must be between 0 and 100.");

        if (values.Sum() <= 0)
            throw new ArgumentException("At least one matching weight must be greater than zero.");

        if (weights.MinimumScoreFilter is < 0 or > 100)
            throw new ArgumentException("MinimumScoreFilter must be between 0 and 100.");
    }

    private static Dictionary<string, string[]> ValidateAndNormalizeTransitions(Dictionary<string, string[]> transitions)
    {
        if (transitions.Count == 0)
            throw new ArgumentException("AllowedStageTransitions must not be empty.");

        var normalized = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in transitions)
        {
            var fromStage = ApplicationStages.Normalize(kvp.Key)
                ?? throw new ArgumentException($"Unknown source stage '{kvp.Key}' in AllowedStageTransitions.");

            var targets = new List<string>();
            foreach (var rawTarget in kvp.Value ?? [])
            {
                var target = ApplicationStages.Normalize(rawTarget)
                    ?? throw new ArgumentException($"Unknown target stage '{rawTarget}' in AllowedStageTransitions.");
                if (!targets.Contains(target, StringComparer.OrdinalIgnoreCase))
                    targets.Add(target);
            }

            normalized[fromStage] = targets.ToArray();
        }

        foreach (var stage in ApplicationStages.All)
        {
            if (!normalized.ContainsKey(stage) &&
                ApplicationStages.DefaultTransitions.TryGetValue(stage, out var fallback))
            {
                normalized[stage] = fallback;
            }
        }

        return normalized;
    }

    private async Task UpsertCandidateProfileAsync(CandidateProfile imported, CancellationToken ct)
    {
        if (!ValidationHelpers.IsValidOptionalEmail(imported.Email))
            throw new ArgumentException("Imported CandidateProfile email is invalid.");

        if (!ValidationHelpers.IsSafeHttpUrl(imported.LinkedInUrl) ||
            !ValidationHelpers.IsSafeHttpUrl(imported.GitHubUrl) ||
            !ValidationHelpers.IsSafeHttpUrl(imported.PortfolioUrl))
        {
            throw new ArgumentException("Imported CandidateProfile contains an unsafe or invalid URL.");
        }

        var profile = await db.CandidateProfiles.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (profile is null)
        {
            profile = new CandidateProfile { Id = 1, WorkspaceId = db.CurrentWorkspaceId };
            db.CandidateProfiles.Add(profile);
        }

        profile.FullName = ValidationHelpers.SanitizeBounded(imported.FullName, 200);
        profile.Email = ValidationHelpers.SanitizeBounded(imported.Email, 254);
        profile.Phone = ValidationHelpers.SanitizeBounded(imported.Phone, 50);
        profile.Headline = ValidationHelpers.SanitizeBounded(imported.Headline, 300);
        profile.Summary = ValidationHelpers.SanitizeBounded(imported.Summary, 4000);
        profile.YearsExperience = Math.Max(0, imported.YearsExperience);
        profile.Skills = ValidationHelpers.NormalizeStringList(imported.Skills, 200, 120);
        profile.Locations = ValidationHelpers.NormalizeStringList(imported.Locations, 50, 120);
        profile.RemotePreferred = imported.RemotePreferred;
        profile.NoticePeriod = ValidationHelpers.SanitizeOptionalBounded(imported.NoticePeriod, 100);
        profile.ExpectedSalary = ValidationHelpers.SanitizeOptionalBounded(imported.ExpectedSalary, 120);
        profile.CurrentCompensation = ValidationHelpers.SanitizeOptionalBounded(imported.CurrentCompensation, 120);
        profile.WorkAuthorization = ValidationHelpers.SanitizeOptionalBounded(imported.WorkAuthorization, 200);
        profile.LinkedInUrl = ValidationHelpers.SanitizeOptionalBounded(imported.LinkedInUrl, 500);
        profile.GitHubUrl = ValidationHelpers.SanitizeOptionalBounded(imported.GitHubUrl, 500);
        profile.PortfolioUrl = ValidationHelpers.SanitizeOptionalBounded(imported.PortfolioUrl, 500);
        profile.PreferredWorkModes = ValidationHelpers.NormalizeStringList(imported.PreferredWorkModes, 10, 40);
        profile.PreferredJobTitles = ValidationHelpers.NormalizeStringList(imported.PreferredJobTitles, 30, 120);
        profile.EmploymentTypes = ValidationHelpers.NormalizeStringList(imported.EmploymentTypes, 10, 40);
        profile.EmploymentHistoryJson = ValidationHelpers.IsJsonArray(imported.EmploymentHistoryJson) ? imported.EmploymentHistoryJson : "[]";
        profile.EducationJson = ValidationHelpers.IsJsonArray(imported.EducationJson) ? imported.EducationJson : "[]";
        profile.SkillDetailsJson = ValidationHelpers.IsJsonArray(imported.SkillDetailsJson) ? imported.SkillDetailsJson : "[]";
        profile.ProjectsJson = ValidationHelpers.IsJsonArray(imported.ProjectsJson) ? imported.ProjectsJson : "[]";
        profile.AchievementsJson = ValidationHelpers.IsJsonArray(imported.AchievementsJson) ? imported.AchievementsJson : "[]";
        profile.CertificationsJson = ValidationHelpers.IsJsonArray(imported.CertificationsJson) ? imported.CertificationsJson : "[]";
        profile.UpdatedAtUtc = DateTime.UtcNow;
    }

    private async Task UpsertWorkspaceSettingsAsync(WorkspaceSettings imported, CancellationToken ct)
    {
        var weights = ParseMatchingWeights(imported.MatchingWeightsJson);
        ValidateMatchingWeights(weights);

        var transitions = ApplicationService.ParseTransitions(imported.AllowedStageTransitionsJson);
        var retention = Math.Clamp(imported.RetentionDays, 1, 3650);
        var stale = Math.Clamp(imported.AutoMarkStaleAfterDays, 1, 365);

        var settings = await EnsureSettingsRowAsync(ct);
        settings.MatchingWeightsJson = JsonSerializer.Serialize(weights, CaseInsensitiveJsonOptions);
        settings.AllowedStageTransitionsJson = JsonSerializer.Serialize(transitions, CaseInsensitiveJsonOptions);
        settings.RetentionDays = retention;
        settings.AutoMarkStaleAfterDays = stale;
        settings.PreferInteractionsApi = imported.PreferInteractionsApi;
        settings.UpdatedAtUtc = DateTime.UtcNow;
    }

    private static Guid MapImportId(Guid rawId, ISet<Guid> foreignIds, Dictionary<Guid, Guid> idMap)
    {
        if (rawId == Guid.Empty)
            return Guid.NewGuid();
        if (idMap.TryGetValue(rawId, out var mapped))
            return mapped;
        if (!foreignIds.Contains(rawId))
            return rawId;
        var next = Guid.NewGuid();
        idMap[rawId] = next;
        return next;
    }

    private static Guid? ResolveMappedId(Guid? rawId, Dictionary<Guid, Guid> idMap) =>
        rawId is null ? null : idMap.TryGetValue(rawId.Value, out var mapped) ? mapped : rawId.Value;

    private async Task<int> UpsertJobSourcesAsync(
        List<JobSource> sources,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existingByKey = await db.JobSources.ToDictionaryAsync(
            x => $"{x.Provider.ToLowerInvariant()}:{x.BoardSlug.ToLowerInvariant()}",
            ct);
        var existingById = await db.JobSources.ToDictionaryAsync(x => x.Id, ct);

        foreach (var src in sources)
        {
            if (string.IsNullOrWhiteSpace(src.Provider) || string.IsNullOrWhiteSpace(src.BoardSlug))
                continue;

            var id = MapImportId(src.Id, foreignIds, idMap);
            var key = $"{src.Provider.Trim().ToLowerInvariant()}:{src.BoardSlug.Trim().ToLowerInvariant()}";

            if (existingById.TryGetValue(id, out var target) || existingByKey.TryGetValue(key, out target))
            {
                if (src.Id != Guid.Empty && target.Id != src.Id)
                    idMap[src.Id] = target.Id;
                target.DisplayName = ValidationHelpers.SanitizeBounded(src.DisplayName, 200);
                target.Enabled = src.Enabled;
                target.DefaultKeywords = ValidationHelpers.SanitizeOptionalBounded(src.DefaultKeywords, 300);
                target.LastSyncStatus = ValidationHelpers.SanitizeBounded(src.LastSyncStatus, 40);
                target.LastError = ValidationHelpers.SanitizeOptionalBounded(src.LastError, 1000);
                target.LastJobCount = Math.Max(0, src.LastJobCount);
                target.LastSyncedAtUtc = src.LastSyncedAtUtc is not null ? ApplicationService.EnsureUtc(src.LastSyncedAtUtc.Value) : null;
            }
            else
            {
                target = new JobSource
                {
                    Id = id,
                    Provider = ValidationHelpers.SanitizeBounded(src.Provider, 40),
                    BoardSlug = ValidationHelpers.SanitizeBounded(src.BoardSlug, 120),
                    DisplayName = ValidationHelpers.SanitizeBounded(src.DisplayName, 200),
                    Enabled = src.Enabled,
                    DefaultKeywords = ValidationHelpers.SanitizeOptionalBounded(src.DefaultKeywords, 300),
                    LastSyncStatus = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(src.LastSyncStatus) ? "Never" : src.LastSyncStatus, 40),
                    LastError = ValidationHelpers.SanitizeOptionalBounded(src.LastError, 1000),
                    LastJobCount = Math.Max(0, src.LastJobCount),
                    LastSyncedAtUtc = src.LastSyncedAtUtc is not null ? ApplicationService.EnsureUtc(src.LastSyncedAtUtc.Value) : null,
                    CreatedAtUtc = src.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(src.CreatedAtUtc)
                };
                db.JobSources.Add(target);
                existingById[target.Id] = target;
                existingByKey[key] = target;
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertResumesAsync(
        List<ResumeBackupMetadataDto> resumes,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        bool requireFileContent,
        CancellationToken ct)
    {
        const int maxResumeFileSizeBytes = 10 * 1024 * 1024;
        var count = 0;
        var existing = await db.ResumeDocuments.ToDictionaryAsync(x => x.Id, ct);

        foreach (var item in resumes)
        {
            if (item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.FileName))
                continue;

            var targetId = MapImportId(item.Id, foreignIds, idMap);
            var safeFileName = Path.GetFileName(item.FileName);
            var extension = Path.GetExtension(safeFileName).ToLowerInvariant();
            string storagePath = existing.TryGetValue(targetId, out var current)
                ? current.StoragePath
                : "";

            if (!string.IsNullOrWhiteSpace(item.FileContentBase64))
            {
                if (item.FileContentBase64.Length > 14_000_000)
                    throw new ArgumentException($"Resume '{safeFileName}' attachment exceeds the allowed encoded size.");

                byte[] fileBytes;
                try
                {
                    fileBytes = Convert.FromBase64String(item.FileContentBase64);
                }
                catch (FormatException ex)
                {
                    throw new ArgumentException($"Resume '{safeFileName}' has invalid base64 attachment data.", ex);
                }

                if (fileBytes.Length is 0 or > maxResumeFileSizeBytes || fileBytes.Length != item.SizeBytes)
                    throw new ArgumentException($"Resume '{safeFileName}' attachment has an invalid file size.");

                var validSignature = extension switch
                {
                    ".pdf" => fileBytes.AsSpan().StartsWith("%PDF-"u8),
                    ".docx" => fileBytes.Length >= 4 &&
                               fileBytes[0] == 0x50 && fileBytes[1] == 0x4B &&
                               fileBytes[2] == 0x03 && fileBytes[3] == 0x04,
                    _ => false
                };
                if (!validSignature)
                    throw new ArgumentException($"Resume '{safeFileName}' attachment does not match a supported PDF or DOCX file.");

                var actualHash = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(item.FileSha256) ||
                    !string.Equals(actualHash, item.FileSha256, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"Resume '{safeFileName}' failed SHA-256 integrity verification.");

                var root = ResolveResumeStorageRoot();
                var workspaceDir = ValidationHelpers.EnsureSafePathInsideRoot(
                    root,
                    Path.Combine(root, db.CurrentWorkspaceId.ToString("N")));
                Directory.CreateDirectory(workspaceDir);
                var candidatePath = Path.Combine(workspaceDir, $"{targetId:N}{extension}");
                storagePath = ValidationHelpers.EnsureSafePathInsideRoot(root, candidatePath);
                await File.WriteAllBytesAsync(storagePath, fileBytes, ct);
            }
            else if (requireFileContent && item.SizeBytes > 0)
            {
                throw new ArgumentException($"Backup schema 1.1 requires the original file attachment for resume '{safeFileName}'.");
            }

            if (existing.TryGetValue(targetId, out var target))
            {
                target.FileName = ValidationHelpers.SanitizeBounded(safeFileName, 255);
                target.StoragePath = storagePath;
                target.ContentType = ValidationHelpers.SanitizeBounded(item.ContentType, 150);
                target.SizeBytes = Math.Max(0, item.SizeBytes);
                target.ExtractedText = ValidationHelpers.SanitizeBounded(item.ExtractedText, 30_000);
                target.VersionLabel = ValidationHelpers.SanitizeBounded(item.VersionLabel, 120);
                target.TargetRole = ValidationHelpers.SanitizeOptionalBounded(item.TargetRole, 200);
                target.IsPrimary = item.IsPrimary;
                target.ParseStatus = ValidationHelpers.SanitizeBounded(item.ParseStatus, 40);
                target.ParseSource = ValidationHelpers.SanitizeBounded(item.ParseSource, 40);
                target.ParseWarning = ValidationHelpers.SanitizeOptionalBounded(item.ParseWarning, 1000);
                target.ParsedProfileJson = ValidationHelpers.IsJsonObject(item.ParsedProfileJson) ? item.ParsedProfileJson : "{}";
                target.FileSha256 = ValidationHelpers.SanitizeBounded(item.FileSha256, 64);
            }
            else
            {
                target = new ResumeDocument
                {
                    Id = targetId,
                    FileName = ValidationHelpers.SanitizeBounded(safeFileName, 255),
                    StoragePath = storagePath,
                    ContentType = ValidationHelpers.SanitizeBounded(item.ContentType, 150),
                    SizeBytes = Math.Max(0, item.SizeBytes),
                    ExtractedText = ValidationHelpers.SanitizeBounded(item.ExtractedText, 30_000),
                    UploadedAtUtc = item.UploadedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(item.UploadedAtUtc),
                    VersionLabel = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(item.VersionLabel) ? "Imported Resume" : item.VersionLabel, 120),
                    TargetRole = ValidationHelpers.SanitizeOptionalBounded(item.TargetRole, 200),
                    IsPrimary = item.IsPrimary,
                    ParseStatus = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(item.ParseStatus) ? "Completed" : item.ParseStatus, 40),
                    ParseSource = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(item.ParseSource) ? "Imported" : item.ParseSource, 40),
                    ParseWarning = ValidationHelpers.SanitizeOptionalBounded(item.ParseWarning, 1000),
                    ParsedProfileJson = ValidationHelpers.IsJsonObject(item.ParsedProfileJson) ? item.ParsedProfileJson : "{}",
                    FileSha256 = ValidationHelpers.SanitizeBounded(item.FileSha256, 64)
                };
                db.ResumeDocuments.Add(target);
                existing[target.Id] = target;
            }

            if (string.IsNullOrWhiteSpace(storagePath))
            {
                target.ParseWarning = ValidationHelpers.SanitizeOptionalBounded(
                    string.Join(" ", new[] { target.ParseWarning, "Original resume file was not present in this legacy backup; upload the file again to enable downloads." }.Where(x => !string.IsNullOrWhiteSpace(x))),
                    1000);
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertJobPostingsAsync(
        List<JobPosting> jobs,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existingById = await db.JobPostings.ToDictionaryAsync(x => x.Id, ct);
        var existingByExt = await db.JobPostings.ToDictionaryAsync(x => x.ExternalId, StringComparer.OrdinalIgnoreCase, ct);

        foreach (var job in jobs)
        {
            if (string.IsNullOrWhiteSpace(job.ExternalId) || string.IsNullOrWhiteSpace(job.Title))
                continue;

            var id = MapImportId(job.Id, foreignIds, idMap);
            var safeUrl = ValidationHelpers.IsSafeHttpUrl(job.Url) ? ValidationHelpers.SanitizeBounded(job.Url, 2048) : "";
            var safeCanonicalUrl = ValidationHelpers.IsSafeHttpUrl(job.CanonicalUrl) ? ValidationHelpers.SanitizeBounded(job.CanonicalUrl, 2048) : safeUrl;

            if (existingById.TryGetValue(id, out var target) || existingByExt.TryGetValue(job.ExternalId.Trim(), out target))
            {
                if (job.Id != Guid.Empty && target.Id != job.Id)
                    idMap[job.Id] = target.Id;
                target.Source = ValidationHelpers.SanitizeBounded(job.Source, 60);
                target.Company = ValidationHelpers.SanitizeBounded(job.Company, 300);
                target.Title = ValidationHelpers.SanitizeBounded(job.Title, 500);
                target.Location = ValidationHelpers.SanitizeBounded(job.Location, 300);
                target.Url = safeUrl;
                target.CanonicalUrl = safeCanonicalUrl;
                target.Description = job.Description ?? "";
                target.IsRemote = job.IsRemote;
                target.Skills = ValidationHelpers.NormalizeStringList(job.Skills, 100, 120);
                target.PreferredSkills = ValidationHelpers.NormalizeStringList(job.PreferredSkills, 100, 120);
                target.WorkMode = ValidationHelpers.SanitizeBounded(job.WorkMode, 40);
                target.EmploymentType = ValidationHelpers.SanitizeBounded(job.EmploymentType, 60);
                target.ExperienceLevel = ValidationHelpers.SanitizeBounded(job.ExperienceLevel, 60);
                target.MinYearsExperience = job.MinYearsExperience;
                target.CompensationText = ValidationHelpers.SanitizeOptionalBounded(job.CompensationText, 200);
                target.RequirementsJson = ValidationHelpers.IsJsonObject(job.RequirementsJson) ? job.RequirementsJson : "{}";
                target.LastSeenAtUtc = job.LastSeenAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(job.LastSeenAtUtc);
                target.ExpiresAtUtc = job.ExpiresAtUtc is not null ? ApplicationService.EnsureUtc(job.ExpiresAtUtc.Value) : null;
                target.IsStale = job.IsStale;
                target.IsSaved = job.IsSaved;
                target.SavedAtUtc = job.SavedAtUtc is not null ? ApplicationService.EnsureUtc(job.SavedAtUtc.Value) : null;
                target.IsDismissed = job.IsDismissed;
                target.DismissReason = ValidationHelpers.SanitizeOptionalBounded(job.DismissReason, 300);
                target.DismissedAtUtc = job.DismissedAtUtc is not null ? ApplicationService.EnsureUtc(job.DismissedAtUtc.Value) : null;
                target.LinkStatus = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(job.LinkStatus) ? "Valid" : job.LinkStatus, 40);
                target.AiMatchAnalysisJson = ValidationHelpers.IsJsonObject(job.AiMatchAnalysisJson) ? job.AiMatchAnalysisJson : null;
            }
            else
            {
                target = new JobPosting
                {
                    Id = id,
                    ExternalId = ValidationHelpers.SanitizeBounded(job.ExternalId, 300),
                    Source = ValidationHelpers.SanitizeBounded(job.Source, 60),
                    Company = ValidationHelpers.SanitizeBounded(job.Company, 300),
                    Title = ValidationHelpers.SanitizeBounded(job.Title, 500),
                    Location = ValidationHelpers.SanitizeBounded(job.Location, 300),
                    Url = safeUrl,
                    CanonicalUrl = safeCanonicalUrl,
                    CanonicalKey = ValidationHelpers.SanitizeBounded(job.CanonicalKey, 400),
                    Description = job.Description ?? "",
                    IsRemote = job.IsRemote,
                    Skills = ValidationHelpers.NormalizeStringList(job.Skills, 100, 120),
                    PreferredSkills = ValidationHelpers.NormalizeStringList(job.PreferredSkills, 100, 120),
                    DiscoveredAtUtc = job.DiscoveredAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(job.DiscoveredAtUtc),
                    WorkMode = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(job.WorkMode) ? "Unknown" : job.WorkMode, 40),
                    EmploymentType = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(job.EmploymentType) ? "Full-time" : job.EmploymentType, 60),
                    ExperienceLevel = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(job.ExperienceLevel) ? "Unspecified" : job.ExperienceLevel, 60),
                    MinYearsExperience = job.MinYearsExperience,
                    CompensationText = ValidationHelpers.SanitizeOptionalBounded(job.CompensationText, 200),
                    RequirementsJson = ValidationHelpers.IsJsonObject(job.RequirementsJson) ? job.RequirementsJson : "{}",
                    LastSeenAtUtc = job.LastSeenAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(job.LastSeenAtUtc),
                    ExpiresAtUtc = job.ExpiresAtUtc is not null ? ApplicationService.EnsureUtc(job.ExpiresAtUtc.Value) : null,
                    IsStale = job.IsStale,
                    IsSaved = job.IsSaved,
                    SavedAtUtc = job.SavedAtUtc is not null ? ApplicationService.EnsureUtc(job.SavedAtUtc.Value) : null,
                    IsDismissed = job.IsDismissed,
                    DismissReason = ValidationHelpers.SanitizeOptionalBounded(job.DismissReason, 300),
                    DismissedAtUtc = job.DismissedAtUtc is not null ? ApplicationService.EnsureUtc(job.DismissedAtUtc.Value) : null,
                    LinkStatus = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(job.LinkStatus) ? "Valid" : job.LinkStatus, 40),
                    AiMatchAnalysisJson = ValidationHelpers.IsJsonObject(job.AiMatchAnalysisJson) ? job.AiMatchAnalysisJson : null
                };
                db.JobPostings.Add(target);
                existingById[target.Id] = target;
                existingByExt[target.ExternalId] = target;
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertTailoredResumesAsync(
        List<TailoredResume> items,
        HashSet<Guid> knownJobIds,
        HashSet<Guid> knownResumeIds,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existing = await db.TailoredResumes.ToDictionaryAsync(x => x.Id, ct);

        foreach (var item in items)
        {
            var mappedJobId = ResolveMappedId(item.JobPostingId, idMap) ?? Guid.Empty;
            if (item.Id == Guid.Empty || !knownJobIds.Contains(mappedJobId))
                continue;

            var targetId = MapImportId(item.Id, foreignIds, idMap);
            var mappedSourceResumeId = ResolveMappedId(item.SourceResumeDocumentId, idMap);
            var sourceResumeId = mappedSourceResumeId is not null && knownResumeIds.Contains(mappedSourceResumeId.Value)
                ? mappedSourceResumeId
                : null;

            if (existing.TryGetValue(targetId, out var target))
            {
                target.SourceResumeDocumentId = sourceResumeId;
                target.Title = ValidationHelpers.SanitizeBounded(item.Title, 300);
                target.TargetRole = ValidationHelpers.SanitizeBounded(item.TargetRole, 300);
                target.Company = ValidationHelpers.SanitizeBounded(item.Company, 300);
                target.VacancyAnalysisJson = ValidationHelpers.IsJsonObject(item.VacancyAnalysisJson) ? item.VacancyAnalysisJson : "{}";
                target.ImprovementSuggestionsJson = ValidationHelpers.IsJsonArray(item.ImprovementSuggestionsJson) ? item.ImprovementSuggestionsJson : "[]";
                target.ContentJson = ValidationHelpers.IsJsonObject(item.ContentJson) ? item.ContentJson : "{}";
                target.RenderedMarkdown = item.RenderedMarkdown ?? "";
                target.UpdatedAtUtc = DateTime.UtcNow;
            }
            else
            {
                target = new TailoredResume
                {
                    Id = targetId,
                    JobPostingId = mappedJobId,
                    SourceResumeDocumentId = sourceResumeId,
                    Title = ValidationHelpers.SanitizeBounded(item.Title, 300),
                    TargetRole = ValidationHelpers.SanitizeBounded(item.TargetRole, 300),
                    Company = ValidationHelpers.SanitizeBounded(item.Company, 300),
                    VacancyAnalysisJson = ValidationHelpers.IsJsonObject(item.VacancyAnalysisJson) ? item.VacancyAnalysisJson : "{}",
                    ImprovementSuggestionsJson = ValidationHelpers.IsJsonArray(item.ImprovementSuggestionsJson) ? item.ImprovementSuggestionsJson : "[]",
                    ContentJson = ValidationHelpers.IsJsonObject(item.ContentJson) ? item.ContentJson : "{}",
                    RenderedMarkdown = item.RenderedMarkdown ?? "",
                    CreatedAtUtc = item.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(item.CreatedAtUtc),
                    UpdatedAtUtc = item.UpdatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(item.UpdatedAtUtc)
                };
                db.TailoredResumes.Add(target);
                existing[target.Id] = target;
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertJobApplicationsAsync(
        List<JobApplication> apps,
        HashSet<Guid> knownJobIds,
        HashSet<Guid> knownResumeIds,
        HashSet<Guid> knownTailoredIds,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existingById = await db.JobApplications.ToDictionaryAsync(x => x.Id, ct);
        var existingByJob = await db.JobApplications.ToDictionaryAsync(x => x.JobPostingId, ct);

        foreach (var app in apps)
        {
            var mappedJobId = ResolveMappedId(app.JobPostingId, idMap) ?? Guid.Empty;
            if (!knownJobIds.Contains(mappedJobId))
                continue;

            var normalizedStatus = ApplicationStages.Normalize(app.Status) ?? ApplicationStages.Preparing;
            if (!ValidationHelpers.IsValidOptionalEmail(app.RecruiterEmail))
                throw new ArgumentException("Imported application contains an invalid RecruiterEmail.");

            var mappedResumeId = ResolveMappedId(app.ResumeDocumentId, idMap);
            var resumeId = mappedResumeId is not null && knownResumeIds.Contains(mappedResumeId.Value)
                ? mappedResumeId
                : null;
            var mappedTailoredId = ResolveMappedId(app.TailoredResumeId, idMap);
            var tailoredId = mappedTailoredId is not null && knownTailoredIds.Contains(mappedTailoredId.Value)
                ? mappedTailoredId
                : null;
            var id = MapImportId(app.Id, foreignIds, idMap);

            if (existingById.TryGetValue(id, out var target) || existingByJob.TryGetValue(mappedJobId, out target))
            {
                if (app.Id != Guid.Empty && target.Id != app.Id)
                    idMap[app.Id] = target.Id;
                target.ResumeDocumentId = resumeId;
                target.TailoredResumeId = tailoredId;
                target.Status = normalizedStatus;
                target.Notes = app.Notes ?? "";
                target.CoverLetter = app.CoverLetter ?? "";
                target.AppliedAtUtc = app.AppliedAtUtc is not null ? ApplicationService.EnsureUtc(app.AppliedAtUtc.Value) : null;
                target.FollowUpAtUtc = app.FollowUpAtUtc is not null ? ApplicationService.EnsureUtc(app.FollowUpAtUtc.Value) : null;
                target.InterviewAtUtc = app.InterviewAtUtc is not null ? ApplicationService.EnsureUtc(app.InterviewAtUtc.Value) : null;
                target.RecruiterName = ValidationHelpers.SanitizeOptionalBounded(app.RecruiterName, 200);
                target.RecruiterEmail = ValidationHelpers.SanitizeOptionalBounded(app.RecruiterEmail, 254);
                target.RecruiterNotes = ValidationHelpers.SanitizeOptionalBounded(app.RecruiterNotes, 1000);
                target.CompensationDetails = ValidationHelpers.SanitizeOptionalBounded(app.CompensationDetails, 300);
                target.RoleCategory = ValidationHelpers.SanitizeOptionalBounded(app.RoleCategory, 120);
                target.ApplicationAnswersJson = ValidationHelpers.IsJsonArray(app.ApplicationAnswersJson) ? app.ApplicationAnswersJson : "[]";
                target.OutreachDraftsJson = ValidationHelpers.IsJsonArray(app.OutreachDraftsJson) ? app.OutreachDraftsJson : "[]";
                target.AttachmentsJson = ValidationHelpers.IsJsonArray(app.AttachmentsJson) ? app.AttachmentsJson : "[]";
                target.UpdatedAtUtc = DateTime.UtcNow;
            }
            else
            {
                target = new JobApplication
                {
                    Id = id,
                    JobPostingId = mappedJobId,
                    ResumeDocumentId = resumeId,
                    TailoredResumeId = tailoredId,
                    Status = normalizedStatus,
                    Notes = app.Notes ?? "",
                    CoverLetter = app.CoverLetter ?? "",
                    CreatedAtUtc = app.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(app.CreatedAtUtc),
                    UpdatedAtUtc = app.UpdatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(app.UpdatedAtUtc),
                    AppliedAtUtc = app.AppliedAtUtc is not null ? ApplicationService.EnsureUtc(app.AppliedAtUtc.Value) : null,
                    FollowUpAtUtc = app.FollowUpAtUtc is not null ? ApplicationService.EnsureUtc(app.FollowUpAtUtc.Value) : null,
                    InterviewAtUtc = app.InterviewAtUtc is not null ? ApplicationService.EnsureUtc(app.InterviewAtUtc.Value) : null,
                    RecruiterName = ValidationHelpers.SanitizeOptionalBounded(app.RecruiterName, 200),
                    RecruiterEmail = ValidationHelpers.SanitizeOptionalBounded(app.RecruiterEmail, 254),
                    RecruiterNotes = ValidationHelpers.SanitizeOptionalBounded(app.RecruiterNotes, 1000),
                    CompensationDetails = ValidationHelpers.SanitizeOptionalBounded(app.CompensationDetails, 300),
                    RoleCategory = ValidationHelpers.SanitizeOptionalBounded(app.RoleCategory, 120),
                    ApplicationAnswersJson = ValidationHelpers.IsJsonArray(app.ApplicationAnswersJson) ? app.ApplicationAnswersJson : "[]",
                    OutreachDraftsJson = ValidationHelpers.IsJsonArray(app.OutreachDraftsJson) ? app.OutreachDraftsJson : "[]",
                    AttachmentsJson = ValidationHelpers.IsJsonArray(app.AttachmentsJson) ? app.AttachmentsJson : "[]"
                };
                db.JobApplications.Add(target);
                existingById[target.Id] = target;
                existingByJob[target.JobPostingId] = target;
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertApplicationEventsAsync(
        List<ApplicationEvent> events,
        HashSet<Guid> knownAppIds,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existingIds = await db.ApplicationEvents.Select(x => x.Id).ToHashSetAsync(ct);

        foreach (var ev in events)
        {
            var mappedAppId = ResolveMappedId(ev.JobApplicationId, idMap) ?? Guid.Empty;
            if (ev.Id == Guid.Empty || !knownAppIds.Contains(mappedAppId))
                continue;

            var targetId = MapImportId(ev.Id, foreignIds, idMap);
            if (existingIds.Contains(targetId))
                continue;

            db.ApplicationEvents.Add(new ApplicationEvent
            {
                Id = targetId,
                JobApplicationId = mappedAppId,
                EventType = ValidationHelpers.SanitizeBounded(ev.EventType, 60),
                FromStage = ValidationHelpers.SanitizeOptionalBounded(ev.FromStage, 50),
                ToStage = ValidationHelpers.SanitizeOptionalBounded(ev.ToStage, 50),
                Summary = ValidationHelpers.SanitizeBounded(ev.Summary, 1000),
                CreatedAtUtc = ev.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(ev.CreatedAtUtc)
            });
            existingIds.Add(targetId);
            count++;
        }

        return count;
    }

    private async Task<int> UpsertFollowUpTasksAsync(
        List<FollowUpTask> tasks,
        HashSet<Guid> knownAppIds,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existing = await db.FollowUpTasks.ToDictionaryAsync(x => x.Id, ct);

        foreach (var task in tasks)
        {
            var mappedAppId = ResolveMappedId(task.JobApplicationId, idMap) ?? Guid.Empty;
            if (task.Id == Guid.Empty || !knownAppIds.Contains(mappedAppId))
                continue;

            var targetId = MapImportId(task.Id, foreignIds, idMap);
            if (existing.TryGetValue(targetId, out var target))
            {
                target.Title = ValidationHelpers.SanitizeBounded(task.Title, 300);
                target.DueAtUtc = ApplicationService.EnsureUtc(task.DueAtUtc);
                target.IsCompleted = task.IsCompleted;
                target.CompletedAtUtc = task.CompletedAtUtc is not null ? ApplicationService.EnsureUtc(task.CompletedAtUtc.Value) : null;
                target.Notes = ValidationHelpers.SanitizeBounded(task.Notes, 1000);
            }
            else
            {
                target = new FollowUpTask
                {
                    Id = targetId,
                    JobApplicationId = mappedAppId,
                    Title = ValidationHelpers.SanitizeBounded(task.Title, 300),
                    DueAtUtc = ApplicationService.EnsureUtc(task.DueAtUtc),
                    IsCompleted = task.IsCompleted,
                    CompletedAtUtc = task.CompletedAtUtc is not null ? ApplicationService.EnsureUtc(task.CompletedAtUtc.Value) : null,
                    Notes = ValidationHelpers.SanitizeBounded(task.Notes, 1000),
                    CreatedAtUtc = task.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(task.CreatedAtUtc)
                };
                db.FollowUpTasks.Add(target);
                existing[target.Id] = target;
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertInterviewPrepItemsAsync(
        List<InterviewPrepItem> items,
        HashSet<Guid> knownAppIds,
        HashSet<Guid> knownJobIds,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existing = await db.InterviewPrepItems.ToDictionaryAsync(x => x.Id, ct);

        foreach (var item in items)
        {
            if (item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Question))
                continue;

            var targetId = MapImportId(item.Id, foreignIds, idMap);
            var mappedAppId = ResolveMappedId(item.JobApplicationId, idMap);
            var appId = mappedAppId is not null && knownAppIds.Contains(mappedAppId.Value)
                ? mappedAppId
                : null;
            var mappedJobId = ResolveMappedId(item.JobPostingId, idMap);
            var jobId = mappedJobId is not null && knownJobIds.Contains(mappedJobId.Value)
                ? mappedJobId
                : null;

            if (existing.TryGetValue(targetId, out var target))
            {
                target.JobApplicationId = appId;
                target.JobPostingId = jobId;
                target.Category = ValidationHelpers.SanitizeBounded(item.Category, 50);
                target.Question = ValidationHelpers.SanitizeBounded(item.Question, 2000);
                target.StarOutlineJson = ValidationHelpers.IsJsonObject(item.StarOutlineJson) ? item.StarOutlineJson : "{}";
                target.CandidateDraftAnswer = item.CandidateDraftAnswer ?? "";
                target.EvaluationFeedback = item.EvaluationFeedback ?? "";
                target.EvaluationScore = item.EvaluationScore;
                target.Notes = item.Notes ?? "";
                target.IsSaved = item.IsSaved;
                target.UpdatedAtUtc = DateTime.UtcNow;
            }
            else
            {
                target = new InterviewPrepItem
                {
                    Id = targetId,
                    JobApplicationId = appId,
                    JobPostingId = jobId,
                    Category = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(item.Category) ? "Technical" : item.Category, 50),
                    Question = ValidationHelpers.SanitizeBounded(item.Question, 2000),
                    StarOutlineJson = ValidationHelpers.IsJsonObject(item.StarOutlineJson) ? item.StarOutlineJson : "{}",
                    CandidateDraftAnswer = item.CandidateDraftAnswer ?? "",
                    EvaluationFeedback = item.EvaluationFeedback ?? "",
                    EvaluationScore = item.EvaluationScore,
                    Notes = item.Notes ?? "",
                    IsSaved = item.IsSaved,
                    CreatedAtUtc = item.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(item.CreatedAtUtc),
                    UpdatedAtUtc = item.UpdatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(item.UpdatedAtUtc)
                };
                db.InterviewPrepItems.Add(target);
                existing[target.Id] = target;
            }

            count++;
        }

        return count;
    }

    private async Task<int> UpsertCandidateSuggestionsAsync(
        List<CandidateSuggestion> suggestions,
        HashSet<Guid> knownResumeIds,
        HashSet<Guid> foreignIds,
        Dictionary<Guid, Guid> idMap,
        CancellationToken ct)
    {
        var count = 0;
        var existing = await db.CandidateSuggestions.ToDictionaryAsync(x => x.Id, ct);

        foreach (var item in suggestions)
        {
            if (item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.FieldName))
                continue;

            var targetId = MapImportId(item.Id, foreignIds, idMap);
            var mappedResumeId = ResolveMappedId(item.ResumeDocumentId, idMap);
            var resumeId = mappedResumeId is not null && knownResumeIds.Contains(mappedResumeId.Value)
                ? mappedResumeId
                : null;

            if (existing.TryGetValue(targetId, out var target))
            {
                target.ResumeDocumentId = resumeId;
                target.FieldName = ValidationHelpers.SanitizeBounded(item.FieldName, 100);
                target.SuggestedValueJson = string.IsNullOrWhiteSpace(item.SuggestedValueJson) ? "null" : item.SuggestedValueJson;
                target.Rationale = ValidationHelpers.SanitizeBounded(item.Rationale, 1000);
                target.ConfidenceNote = ValidationHelpers.SanitizeBounded(item.ConfidenceNote, 500);
                target.Status = ValidationHelpers.SanitizeBounded(item.Status, 32);
                target.ReviewedAtUtc = item.ReviewedAtUtc is not null ? ApplicationService.EnsureUtc(item.ReviewedAtUtc.Value) : null;
            }
            else
            {
                target = new CandidateSuggestion
                {
                    Id = targetId,
                    ResumeDocumentId = resumeId,
                    FieldName = ValidationHelpers.SanitizeBounded(item.FieldName, 100),
                    SuggestedValueJson = string.IsNullOrWhiteSpace(item.SuggestedValueJson) ? "null" : item.SuggestedValueJson,
                    Rationale = ValidationHelpers.SanitizeBounded(item.Rationale, 1000),
                    ConfidenceNote = ValidationHelpers.SanitizeBounded(item.ConfidenceNote, 500),
                    Status = ValidationHelpers.SanitizeBounded(string.IsNullOrWhiteSpace(item.Status) ? "Pending" : item.Status, 32),
                    CreatedAtUtc = item.CreatedAtUtc == default ? DateTime.UtcNow : ApplicationService.EnsureUtc(item.CreatedAtUtc),
                    ReviewedAtUtc = item.ReviewedAtUtc is not null ? ApplicationService.EnsureUtc(item.ReviewedAtUtc.Value) : null
                };
                db.CandidateSuggestions.Add(target);
                existing[target.Id] = target;
            }

            count++;
        }

        return count;
    }

    private static T DeserializeSection<T>(JsonElement element, string sectionName)
    {
        try
        {
            return element.Deserialize<T>(CaseInsensitiveJsonOptions)
                ?? throw new ArgumentException($"Backup section '{sectionName}' could not be deserialized.");
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Backup section '{sectionName}' contains invalid JSON structure: {ex.Message}");
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string targetName, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(targetName, out value))
                return true;

            foreach (var prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
