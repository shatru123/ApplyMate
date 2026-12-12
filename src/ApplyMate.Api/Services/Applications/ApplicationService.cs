using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed class DuplicateApplicationException(string message) : Exception(message);

public sealed record ExportFileResult(byte[] Bytes, string ContentType, string FileName);

public sealed record StoredScreeningAnswer(
    string Question,
    string ApprovedAnswer,
    string? DraftAnswer,
    List<string> VerifiedFactsUsed,
    List<string> AssumptionsOrMissing,
    DateTime SavedAtUtc);

public sealed record ApplicationDetailDto(
    JobApplication Application,
    List<ApplicationEvent> Events,
    List<FollowUpTask> Tasks,
    List<InterviewPrepItem> InterviewPrepItems,
    IReadOnlyList<string> AllowedNextStages);

internal static class CsvExportHelper
{
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@'];

    public static string FormatCell(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return "";

        var value = raw;
        var trimmedStart = value.TrimStart();
        if (value[0] is '\t' or '\r' ||
            (trimmedStart.Length > 0 && FormulaTriggerChars.Contains(trimmedStart[0])))
        {
            value = "'" + value;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    public static void AppendRow(StringBuilder sb, params string?[] cells)
    {
        for (var i = 0; i < cells.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(FormatCell(cells[i]));
        }
        sb.Append("\r\n");
    }
}

public sealed class ApplicationService(AppDbContext db)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public async Task<List<JobApplication>> ListAsync(
        string? stage,
        string? query,
        string? roleCategory,
        CancellationToken ct)
    {
        var q = db.JobApplications
            .AsNoTracking()
            .Include(x => x.JobPosting)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(stage) && !stage.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStage = ApplicationStages.Normalize(stage)
                ?? throw new ArgumentException($"Invalid application stage filter '{stage}'.");
            q = q.Where(x => x.Status == normalizedStage);
        }

        if (!string.IsNullOrWhiteSpace(roleCategory))
        {
            var rc = roleCategory.Trim().ToLowerInvariant();
            q = q.Where(x => x.RoleCategory != null && x.RoleCategory.ToLower().Contains(rc));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            q = q.Where(x =>
                (x.JobPosting != null &&
                 (x.JobPosting.Title.ToLower().Contains(term) ||
                  x.JobPosting.Company.ToLower().Contains(term) ||
                  x.JobPosting.Location.ToLower().Contains(term))) ||
                x.Notes.ToLower().Contains(term) ||
                (x.RecruiterName != null && x.RecruiterName.ToLower().Contains(term)));
        }

        return await q.OrderByDescending(x => x.UpdatedAtUtc).ToListAsync(ct);
    }

    public async Task<ApplicationDetailDto> GetDetailAsync(Guid id, CancellationToken ct)
    {
        var application = await db.JobApplications
            .AsNoTracking()
            .Include(x => x.JobPosting)
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Application not found.");

        var events = await db.ApplicationEvents
            .AsNoTracking()
            .Where(x => x.JobApplicationId == id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        var tasks = await db.FollowUpTasks
            .AsNoTracking()
            .Where(x => x.JobApplicationId == id)
            .OrderBy(x => x.IsCompleted)
            .ThenBy(x => x.DueAtUtc)
            .ToListAsync(ct);

        var interviewPrep = await db.InterviewPrepItems
            .AsNoTracking()
            .Where(x => x.JobApplicationId == id || x.JobPostingId == application.JobPostingId)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .ToListAsync(ct);

        var transitions = await GetAllowedTransitionsAsync(ct);
        var nextStages = transitions.TryGetValue(application.Status, out var targets)
            ? targets
            : Array.Empty<string>();

        return new ApplicationDetailDto(application, events, tasks, interviewPrep, nextStages);
    }

    public async Task<object> GetStagesMetadataAsync(CancellationToken ct)
    {
        var transitions = await GetAllowedTransitionsAsync(ct);
        return new
        {
            stages = ApplicationStages.All,
            transitions,
            defaultTransitions = ApplicationStages.DefaultTransitions
        };
    }

    public async Task<IReadOnlyDictionary<string, string[]>> GetAllowedTransitionsAsync(CancellationToken ct)
    {
        var settings = await db.WorkspaceSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct);

        return ParseTransitions(settings?.AllowedStageTransitionsJson);
    }

    public async Task<JobApplication> CreateAsync(CreateApplicationRequest req, CancellationToken ct)
    {
        if (req.JobPostingId == Guid.Empty)
            throw new ArgumentException("JobPostingId is required.");

        var job = await db.JobPostings.FirstOrDefaultAsync(x => x.Id == req.JobPostingId, ct)
            ?? throw new KeyNotFoundException("Job not found. Refresh job discovery.");

        if (await db.JobApplications.AnyAsync(x => x.JobPostingId == req.JobPostingId, ct))
            throw new DuplicateApplicationException("An application record already exists for this job.");

        if (req.ResumeDocumentId is not null &&
            !await db.ResumeDocuments.AnyAsync(x => x.Id == req.ResumeDocumentId.Value, ct))
        {
            throw new ArgumentException("Selected resume does not exist.");
        }

        if (req.TailoredResumeId is not null &&
            !await db.TailoredResumes.AnyAsync(x => x.Id == req.TailoredResumeId.Value, ct))
        {
            throw new ArgumentException("Selected tailored resume does not exist.");
        }

        var initialStage = ApplicationStages.Preparing;
        if (!string.IsNullOrWhiteSpace(req.InitialStage))
        {
            initialStage = ApplicationStages.Normalize(req.InitialStage)
                ?? throw new ArgumentException($"Unsupported initial stage '{req.InitialStage}'.");
        }

        if (string.Equals(initialStage, ApplicationStages.Applied, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "New applications cannot be automatically marked as Applied; move through preparation and confirm submission explicitly.");
        }

        var now = DateTime.UtcNow;
        var appRecord = new JobApplication
        {
            JobPostingId = job.Id,
            JobPosting = job,
            ResumeDocumentId = req.ResumeDocumentId,
            TailoredResumeId = req.TailoredResumeId,
            Status = initialStage,
            Notes = ValidationHelpers.SanitizeBounded(req.Notes, 50_000),
            CoverLetter = ValidationHelpers.SanitizeBounded(req.CoverLetter, 50_000),
            RoleCategory = ValidationHelpers.SanitizeOptionalBounded(req.RoleCategory, 120),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.JobApplications.Add(appRecord);
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            JobApplicationId = appRecord.Id,
            EventType = "Created",
            FromStage = null,
            ToStage = appRecord.Status,
            Summary = $"Application created in stage '{appRecord.Status}' for {job.Title} at {job.Company}.",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return appRecord;
    }

    public async Task<JobApplication> UpdateAsync(Guid id, UpdateApplicationRequest req, CancellationToken ct)
    {
        var application = await db.JobApplications
            .Include(x => x.JobPosting)
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Application not found.");

        var normalizedStatus = ApplicationStages.Normalize(req.Status)
            ?? throw new ArgumentException($"Invalid application stage '{req.Status}'.");

        if (!ValidationHelpers.IsValidOptionalEmail(req.RecruiterEmail))
            throw new ArgumentException("RecruiterEmail must be a valid email address.");

        if (req.ApplicationAnswersJson is not null && !ValidationHelpers.IsJsonArray(req.ApplicationAnswersJson))
            throw new ArgumentException("ApplicationAnswersJson must be a valid JSON array.");

        if (req.OutreachDraftsJson is not null && !ValidationHelpers.IsJsonArray(req.OutreachDraftsJson))
            throw new ArgumentException("OutreachDraftsJson must be a valid JSON array.");

        if (req.ResumeDocumentId is not null &&
            !await db.ResumeDocuments.AnyAsync(x => x.Id == req.ResumeDocumentId.Value, ct))
        {
            throw new ArgumentException("Selected resume does not exist.");
        }

        if (req.TailoredResumeId is not null &&
            !await db.TailoredResumes.AnyAsync(x => x.Id == req.TailoredResumeId.Value, ct))
        {
            throw new ArgumentException("Selected tailored resume does not exist.");
        }

        var previousStage = application.Status;
        var stageChanged = !string.Equals(previousStage, normalizedStatus, StringComparison.OrdinalIgnoreCase);

        if (stageChanged)
        {
            var transitions = await GetAllowedTransitionsAsync(ct);
            if (!transitions.TryGetValue(previousStage, out var allowedTargets) ||
                !allowedTargets.Contains(normalizedStatus, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Stage transition from '{previousStage}' to '{normalizedStatus}' is not allowed.");
            }
        }

        var now = DateTime.UtcNow;
        var notesChanged = req.Notes is not null &&
            !string.Equals(application.Notes, ValidationHelpers.SanitizeBounded(req.Notes, 50_000), StringComparison.Ordinal);
        var coverLetterChanged = req.CoverLetter is not null &&
            !string.Equals(application.CoverLetter, ValidationHelpers.SanitizeBounded(req.CoverLetter, 50_000), StringComparison.Ordinal);
        var normalizedInterviewUtc = req.InterviewAtUtc is not null ? EnsureUtc(req.InterviewAtUtc.Value) : (DateTime?)null;
        var interviewChanged = normalizedInterviewUtc is not null && application.InterviewAtUtc != normalizedInterviewUtc;

        application.Status = normalizedStatus;
        if (stageChanged && string.Equals(normalizedStatus, ApplicationStages.Applied, StringComparison.OrdinalIgnoreCase))
            application.AppliedAtUtc ??= now;

        if (req.Notes is not null)
            application.Notes = ValidationHelpers.SanitizeBounded(req.Notes, 50_000);

        if (req.CoverLetter is not null)
            application.CoverLetter = ValidationHelpers.SanitizeBounded(req.CoverLetter, 50_000);

        if (req.ResumeDocumentId is not null)
            application.ResumeDocumentId = req.ResumeDocumentId;

        if (req.TailoredResumeId is not null)
            application.TailoredResumeId = req.TailoredResumeId;

        if (req.FollowUpAtUtc is not null)
            application.FollowUpAtUtc = EnsureUtc(req.FollowUpAtUtc.Value);

        if (normalizedInterviewUtc is not null)
            application.InterviewAtUtc = normalizedInterviewUtc;

        if (req.RecruiterName is not null)
            application.RecruiterName = ValidationHelpers.SanitizeOptionalBounded(req.RecruiterName, 200);

        if (req.RecruiterEmail is not null)
            application.RecruiterEmail = ValidationHelpers.SanitizeOptionalBounded(req.RecruiterEmail, 254);

        if (req.RecruiterNotes is not null)
            application.RecruiterNotes = ValidationHelpers.SanitizeOptionalBounded(req.RecruiterNotes, 1000);

        if (req.CompensationDetails is not null)
            application.CompensationDetails = ValidationHelpers.SanitizeOptionalBounded(req.CompensationDetails, 300);

        if (req.RoleCategory is not null)
            application.RoleCategory = ValidationHelpers.SanitizeOptionalBounded(req.RoleCategory, 120);

        if (req.ApplicationAnswersJson is not null)
            application.ApplicationAnswersJson = req.ApplicationAnswersJson;

        if (req.OutreachDraftsJson is not null)
            application.OutreachDraftsJson = req.OutreachDraftsJson;

        application.UpdatedAtUtc = now;

        if (stageChanged)
        {
            db.ApplicationEvents.Add(new ApplicationEvent
            {
                JobApplicationId = application.Id,
                EventType = "StageChanged",
                FromStage = previousStage,
                ToStage = normalizedStatus,
                Summary = $"Stage moved from '{previousStage}' to '{normalizedStatus}'.",
                CreatedAtUtc = now
            });
        }

        if (interviewChanged)
        {
            db.ApplicationEvents.Add(new ApplicationEvent
            {
                JobApplicationId = application.Id,
                EventType = "InterviewScheduled",
                FromStage = application.Status,
                ToStage = application.Status,
                Summary = $"Interview scheduled for {normalizedInterviewUtc:yyyy-MM-dd HH:mm} UTC.",
                CreatedAtUtc = now
            });
        }

        if (coverLetterChanged)
        {
            db.ApplicationEvents.Add(new ApplicationEvent
            {
                JobApplicationId = application.Id,
                EventType = "CoverLetterUpdated",
                FromStage = application.Status,
                ToStage = application.Status,
                Summary = "Cover letter updated.",
                CreatedAtUtc = now
            });
        }

        if (notesChanged)
        {
            db.ApplicationEvents.Add(new ApplicationEvent
            {
                JobApplicationId = application.Id,
                EventType = "NotesUpdated",
                FromStage = application.Status,
                ToStage = application.Status,
                Summary = "Application notes updated.",
                CreatedAtUtc = now
            });
        }

        await db.SaveChangesAsync(ct);
        return application;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var application = await db.JobApplications.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Application not found.");

        db.JobApplications.Remove(application);
        await db.SaveChangesAsync(ct);
    }

    public async Task<FollowUpTask> AddTaskAsync(Guid applicationId, CreateFollowUpTaskRequest req, CancellationToken ct)
    {
        var application = await db.JobApplications.FirstOrDefaultAsync(x => x.Id == applicationId, ct)
            ?? throw new KeyNotFoundException("Application not found.");

        if (string.IsNullOrWhiteSpace(req.Title))
            throw new ArgumentException("Task title is required.");

        var now = DateTime.UtcNow;
        var task = new FollowUpTask
        {
            JobApplicationId = applicationId,
            Title = ValidationHelpers.SanitizeBounded(req.Title, 300),
            DueAtUtc = EnsureUtc(req.DueAtUtc),
            IsCompleted = false,
            CompletedAtUtc = null,
            Notes = ValidationHelpers.SanitizeBounded(req.Notes, 1000),
            CreatedAtUtc = now
        };

        db.FollowUpTasks.Add(task);
        db.ApplicationEvents.Add(new ApplicationEvent
        {
            JobApplicationId = applicationId,
            EventType = "TaskAdded",
            FromStage = application.Status,
            ToStage = application.Status,
            Summary = $"Follow-up task added: {task.Title} (due {task.DueAtUtc:yyyy-MM-dd}).",
            CreatedAtUtc = now
        });

        application.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<FollowUpTask> UpdateTaskAsync(Guid taskId, UpdateFollowUpTaskRequest req, CancellationToken ct)
    {
        var task = await db.FollowUpTasks.FirstOrDefaultAsync(x => x.Id == taskId, ct)
            ?? throw new KeyNotFoundException("Follow-up task not found.");

        var now = DateTime.UtcNow;
        if (req.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(req.Title))
                throw new ArgumentException("Task title cannot be empty.");
            task.Title = ValidationHelpers.SanitizeBounded(req.Title, 300);
        }

        if (req.DueAtUtc is not null)
            task.DueAtUtc = EnsureUtc(req.DueAtUtc.Value);

        if (req.Notes is not null)
            task.Notes = ValidationHelpers.SanitizeBounded(req.Notes, 1000);

        var completionChanged = req.IsCompleted is not null && req.IsCompleted.Value != task.IsCompleted;
        if (req.IsCompleted is not null)
        {
            task.IsCompleted = req.IsCompleted.Value;
            task.CompletedAtUtc = req.IsCompleted.Value ? (task.CompletedAtUtc ?? now) : null;
        }

        var application = await db.JobApplications.FirstOrDefaultAsync(x => x.Id == task.JobApplicationId, ct);
        if (application is not null)
        {
            application.UpdatedAtUtc = now;
            if (completionChanged)
            {
                db.ApplicationEvents.Add(new ApplicationEvent
                {
                    JobApplicationId = application.Id,
                    EventType = task.IsCompleted ? "TaskCompleted" : "TaskReopened",
                    FromStage = application.Status,
                    ToStage = application.Status,
                    Summary = task.IsCompleted
                        ? $"Follow-up task completed: {task.Title}."
                        : $"Follow-up task reopened: {task.Title}.",
                    CreatedAtUtc = now
                });
            }
        }

        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task DeleteTaskAsync(Guid taskId, CancellationToken ct)
    {
        var task = await db.FollowUpTasks.FirstOrDefaultAsync(x => x.Id == taskId, ct)
            ?? throw new KeyNotFoundException("Follow-up task not found.");

        db.FollowUpTasks.Remove(task);
        await db.SaveChangesAsync(ct);
    }

    public async Task<object> SaveScreeningAnswerAsync(Guid id, SaveApplicationAnswerRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Question))
            throw new ArgumentException("Question is required.");
        if (string.IsNullOrWhiteSpace(req.ApprovedAnswer))
            throw new ArgumentException("ApprovedAnswer is required.");

        var application = await db.JobApplications.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Application not found.");

        var question = ValidationHelpers.SanitizeBounded(req.Question, 1000);
        var approvedAnswer = ValidationHelpers.SanitizeBounded(req.ApprovedAnswer, 10_000);
        var draftAnswer = ValidationHelpers.SanitizeOptionalBounded(req.DraftAnswer, 10_000);
        var verifiedFacts = ValidationHelpers.NormalizeStringList(req.VerifiedFactsUsed, 50, 300);
        var assumptions = ValidationHelpers.NormalizeStringList(req.AssumptionsOrMissing, 50, 300);

        var answers = ParseAnswers(application.ApplicationAnswersJson);
        var now = DateTime.UtcNow;
        var entry = new StoredScreeningAnswer(question, approvedAnswer, draftAnswer, verifiedFacts, assumptions, now);

        var existingIdx = answers.FindIndex(a => string.Equals(a.Question.Trim(), question, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            answers[existingIdx] = entry;
        else
            answers.Add(entry);

        application.ApplicationAnswersJson = JsonSerializer.Serialize(answers, WebJsonOptions);
        application.UpdatedAtUtc = now;

        db.ApplicationEvents.Add(new ApplicationEvent
        {
            JobApplicationId = application.Id,
            EventType = "ScreeningAnswerSaved",
            FromStage = application.Status,
            ToStage = application.Status,
            Summary = $"Saved approved screening answer for: {ValidationHelpers.SanitizeBounded(question, 120)}",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new
        {
            applicationId = application.Id,
            savedAnswer = entry,
            answers
        };
    }

    public async Task<string> DraftCoverLetterAsync(
        Guid id,
        AiAssistantService ai,
        GeminiApiClient gemini,
        CancellationToken ct)
    {
        var application = await db.JobApplications
            .Include(x => x.JobPosting)
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Application not found.");

        if (application.JobPosting is null)
            throw new KeyNotFoundException("Associated job posting was not found.");

        if (!gemini.IsConfigured)
        {
            throw new GeminiApiException(
                GeminiErrorCategory.NotConfigured,
                "Configure GEMINI_API_KEY to generate a cover letter.");
        }

        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        ResumeDocument? resume = null;
        if (application.ResumeDocumentId is not null)
        {
            resume = await db.ResumeDocuments.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == application.ResumeDocumentId.Value, ct);
        }
        resume ??= await db.ResumeDocuments.AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(ct);

        var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, resume);
        var vacancyContext = AiAssistantService.BuildVacancyFactContext(application.JobPosting);

        var prompt =
            $"Write a concise, tailored cover letter for this application using ONLY verified candidate and vacancy facts below.\n\n" +
            $"CANDIDATE FACTS:\n{candidateContext}\n\n" +
            $"VACANCY FACTS:\n{vacancyContext}\n\n" +
            "Requirements: Keep it under 350 words, address the role and company directly, highlight strictly matching experience and skills, " +
            "and do NOT invent metrics, employers, dates, degrees, or qualifications.";

        var systemInstruction =
            "You write accurate, concise job application cover letters grounded strictly in supplied candidate and job facts.";

        var coverLetter = await ai.InvokeTextWorkflowAsync("CoverLetterDraft", prompt, systemInstruction, "medium", ct);

        var now = DateTime.UtcNow;
        application.CoverLetter = coverLetter.Trim();
        application.UpdatedAtUtc = now;

        db.ApplicationEvents.Add(new ApplicationEvent
        {
            JobApplicationId = application.Id,
            EventType = "CoverLetterDrafted",
            FromStage = application.Status,
            ToStage = application.Status,
            Summary = "AI cover letter draft generated (requires user review before submission).",
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return application.CoverLetter;
    }

    public ExportFileResult ExportApplications(List<JobApplication> apps, string format)
    {
        var normalizedFormat = (format ?? "json").Trim().ToLowerInvariant();
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        if (normalizedFormat == "json")
        {
            var payload = apps.Select(a => new
            {
                a.Id,
                a.JobPostingId,
                company = a.JobPosting?.Company ?? "",
                title = a.JobPosting?.Title ?? "",
                location = a.JobPosting?.Location ?? "",
                jobUrl = a.JobPosting?.Url ?? "",
                source = a.JobPosting?.Source ?? "",
                a.Status,
                a.RoleCategory,
                a.AppliedAtUtc,
                a.FollowUpAtUtc,
                a.InterviewAtUtc,
                a.RecruiterName,
                a.RecruiterEmail,
                a.CompensationDetails,
                a.Notes,
                a.CoverLetter,
                a.CreatedAtUtc,
                a.UpdatedAtUtc
            });

            var json = JsonSerializer.Serialize(payload, WebJsonOptions);
            return new ExportFileResult(
                Encoding.UTF8.GetBytes(json),
                "application/json",
                $"applymate-applications-{stamp}.json");
        }

        if (normalizedFormat == "csv")
        {
            var sb = new StringBuilder();
            CsvExportHelper.AppendRow(sb,
                "Id", "JobPostingId", "Company", "Title", "Location", "Source", "JobUrl",
                "Status", "RoleCategory", "AppliedAtUtc", "FollowUpAtUtc", "InterviewAtUtc",
                "RecruiterName", "RecruiterEmail", "CompensationDetails", "Notes", "CreatedAtUtc", "UpdatedAtUtc");

            foreach (var a in apps)
            {
                CsvExportHelper.AppendRow(sb,
                    a.Id.ToString(),
                    a.JobPostingId.ToString(),
                    a.JobPosting?.Company,
                    a.JobPosting?.Title,
                    a.JobPosting?.Location,
                    a.JobPosting?.Source,
                    a.JobPosting?.Url,
                    a.Status,
                    a.RoleCategory,
                    a.AppliedAtUtc?.ToString("O", CultureInfo.InvariantCulture),
                    a.FollowUpAtUtc?.ToString("O", CultureInfo.InvariantCulture),
                    a.InterviewAtUtc?.ToString("O", CultureInfo.InvariantCulture),
                    a.RecruiterName,
                    a.RecruiterEmail,
                    a.CompensationDetails,
                    a.Notes,
                    a.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                    a.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            }

            return new ExportFileResult(
                Encoding.UTF8.GetBytes(sb.ToString()),
                "text/csv; charset=utf-8",
                $"applymate-applications-{stamp}.csv");
        }

        throw new ArgumentException("Export format must be 'json' or 'csv'.");
    }

    internal static IReadOnlyDictionary<string, string[]> ParseTransitions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ApplicationStages.DefaultTransitions;

        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, string[]>>(json);
            if (raw is null || raw.Count == 0)
                return ApplicationStages.DefaultTransitions;

            var normalized = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in raw)
            {
                var fromStage = ApplicationStages.Normalize(kvp.Key);
                if (fromStage is null) continue;

                var targets = (kvp.Value ?? [])
                    .Select(ApplicationStages.Normalize)
                    .Where(s => s is not null)
                    .Cast<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                normalized[fromStage] = targets;
            }

            if (normalized.Count == 0)
                return ApplicationStages.DefaultTransitions;

            foreach (var stage in ApplicationStages.All)
            {
                if (!normalized.ContainsKey(stage) &&
                    ApplicationStages.DefaultTransitions.TryGetValue(stage, out var fallbackTargets))
                {
                    normalized[stage] = fallbackTargets;
                }
            }

            return normalized;
        }
        catch (JsonException)
        {
            return ApplicationStages.DefaultTransitions;
        }
    }

    private static List<StoredScreeningAnswer> ParseAnswers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<StoredScreeningAnswer>>(json, WebJsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
