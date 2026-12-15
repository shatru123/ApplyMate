using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record ResumeSuggestionsRequest(
    Guid? JobPostingId = null,
    Guid? ResumeDocumentId = null,
    string? TargetRole = null,
    string? Tone = null);

internal static class EndpointErrorResults
{
    public static string GetCorrelationId(HttpContext httpContext) =>
        httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? httpContext.TraceIdentifier;

    public static IResult FromGeminiException(HttpContext httpContext, GeminiApiException ex)
    {
        var (statusCode, code) = ex.Category switch
        {
            GeminiErrorCategory.NotConfigured => (StatusCodes.Status400BadRequest, "GEMINI_NOT_CONFIGURED"),
            GeminiErrorCategory.AuthenticationFailed => (StatusCodes.Status502BadGateway, "GEMINI_AUTH_FAILED"),
            GeminiErrorCategory.ModelUnavailable => (StatusCodes.Status502BadGateway, "GEMINI_MODEL_UNAVAILABLE"),
            GeminiErrorCategory.RateLimited or GeminiErrorCategory.QuotaExceeded => (StatusCodes.Status429TooManyRequests, "GEMINI_RATE_LIMITED"),
            GeminiErrorCategory.Timeout => (StatusCodes.Status504GatewayTimeout, "GEMINI_TIMEOUT"),
            GeminiErrorCategory.InvalidRequest => (StatusCodes.Status400BadRequest, "GEMINI_INVALID_REQUEST"),
            _ => (StatusCodes.Status502BadGateway, "GEMINI_UPSTREAM_ERROR")
        };

        var payload = new ApiErrorResponse(ex.SafeMessage, code, GetCorrelationId(httpContext));
        return statusCode == StatusCodes.Status400BadRequest
            ? Results.BadRequest(payload)
            : Results.Json(payload, statusCode: statusCode);
    }
}

public static class AiEndpoints
{
    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/ai/status", async (
            GeminiApiClient gemini,
            AppDbContext db,
            CancellationToken ct) =>
        {
            var logs = await db.AiUsageLogs
                .AsNoTracking()
                .OrderByDescending(x => x.CreatedAtUtc)
                .Take(250)
                .ToListAsync(ct);

            var recentLogs = logs.Take(10).Select(l => new
            {
                l.Id,
                l.Workflow,
                l.Model,
                l.ApiEndpoint,
                l.Success,
                l.ErrorCategory,
                l.InputTokens,
                l.OutputTokens,
                l.ThoughtTokens,
                l.TotalTokens,
                l.LatencyMs,
                l.CreatedAtUtc
            });

            return Results.Ok(new
            {
                configuration = gemini.GetHealthConfigurationSnapshot(),
                usageSummary = new
                {
                    totalCalls = logs.Count,
                    successfulCalls = logs.Count(x => x.Success),
                    failedCalls = logs.Count(x => !x.Success),
                    totalTokens = logs.Sum(x => x.TotalTokens ?? 0),
                    lastCallAtUtc = logs.FirstOrDefault()?.CreatedAtUtc
                },
                recentLogs
            });
        });

        app.MapPost("/api/v1/ai/vacancy-analysis", async (
            AnalyzeJobMatchRequest request,
            AppDbContext db,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (request.JobPostingId == Guid.Empty)
                throw new ArgumentException("JobPostingId is required.");

            var job = await db.JobPostings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == request.JobPostingId, ct)
                ?? throw new KeyNotFoundException("Job posting not found.");

            var vacancyContext = AiAssistantService.BuildVacancyFactContext(job);
            var prompt =
                $"Analyze this job vacancy strictly from the provided vacancy fields and description. " +
                $"Extract required vs preferred skills, seniority level, minimum years of experience (0 if unspecified), key responsibilities, " +
                $"and explicitly list any uncertainties or ambiguities.\n\nVACANCY FACTS:\n{vacancyContext}";

            const string systemInstruction =
                "You analyze job descriptions accurately and neutrally without extrapolating unstated requirements.";

            try
            {
                using var doc = await ai.InvokeStructuredWorkflowAsync(
                    "VacancyAnalysis",
                    prompt,
                    systemInstruction,
                    AiPromptsAndSchemas.VacancyAnalysisSchema,
                    "low",
                    ct);

                return Results.Ok(new
                {
                    jobPostingId = job.Id,
                    model = gemini.ConfiguredModel,
                    analysis = doc.RootElement.Clone()
                });
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        app.MapPost("/api/v1/ai/resume-suggestions", async (
            ResumeSuggestionsRequest? request,
            AppDbContext db,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var req = request ?? new ResumeSuggestionsRequest();
            var profile = await db.CandidateProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == 1, ct)
                ?? new CandidateProfile { Id = 1, WorkspaceId = db.CurrentWorkspaceId };

            ResumeDocument? resume = null;
            if (req.ResumeDocumentId is not null)
            {
                resume = await db.ResumeDocuments
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == req.ResumeDocumentId.Value, ct)
                    ?? throw new KeyNotFoundException("Resume document not found.");
            }
            else
            {
                resume = await db.ResumeDocuments
                    .AsNoTracking()
                    .OrderByDescending(x => x.IsPrimary)
                    .ThenByDescending(x => x.UploadedAtUtc)
                    .FirstOrDefaultAsync(ct);
            }

            JobPosting? job = null;
            if (req.JobPostingId is not null)
            {
                job = await db.JobPostings
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == req.JobPostingId.Value, ct)
                    ?? throw new KeyNotFoundException("Job posting not found.");
            }

            var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, resume);
            var vacancyContext = job is not null ? AiAssistantService.BuildVacancyFactContext(job) : "null";

            var prompt =
                $"Review the candidate's verified profile and resume, and suggest strictly grounded resume improvements " +
                $"(marking requiresCandidateConfirmation=true whenever a candidate must verify/supply metrics or details).\n" +
                $"TargetRole: {ValidationHelpers.SanitizeOptionalBounded(req.TargetRole, 200) ?? "General"}\n" +
                $"Tone: {ValidationHelpers.SanitizeOptionalBounded(req.Tone, 80) ?? "Professional & concise"}\n\n" +
                $"CANDIDATE FACTS:\n{candidateContext}\n\n" +
                $"TARGET VACANCY FACTS:\n{vacancyContext}\n\n" +
                "Never invent skills, metrics, projects, or employers. Report unsupported vacancy requirements in missingEvidenceWarnings.";

            const string systemInstruction =
                "You are a factual resume reviewer. Provide actionable improvement suggestions for candidate review without modifying or fabricating verified candidate facts.";

            try
            {
                using var doc = await ai.InvokeStructuredWorkflowAsync(
                    "ResumeSuggestions",
                    prompt,
                    systemInstruction,
                    AiPromptsAndSchemas.ResumeImprovementSchema,
                    "medium",
                    ct);

                return Results.Ok(new
                {
                    resumeDocumentId = resume?.Id,
                    jobPostingId = job?.Id,
                    model = gemini.ConfiguredModel,
                    requiresCandidateConfirmation = true,
                    suggestions = doc.RootElement.Clone()
                });
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        app.MapPost("/api/v1/ai/screening-question", async (
            ScreeningQuestionRequest request,
            AppDbContext db,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Question))
                throw new ArgumentException("Question is required.");

            var (application, job) = await ResolveTargetContextAsync(db, request.JobApplicationId, request.JobPostingId, ct);
            var profile = await db.CandidateProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == 1, ct)
                ?? new CandidateProfile { Id = 1, WorkspaceId = db.CurrentWorkspaceId };

            var resume = await ResolveCandidateResumeAsync(db, application?.ResumeDocumentId, ct);
            var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, resume);
            var vacancyContext = job is not null ? AiAssistantService.BuildVacancyFactContext(job) : "null";
            var cleanQuestion = ValidationHelpers.SanitizeBounded(request.Question, 2000);

            var prompt =
                $"Draft a grounded response to this job application screening question for user review and editing.\n\n" +
                $"SCREENING QUESTION:\n{cleanQuestion}\n\n" +
                $"VERIFIED CANDIDATE FACTS:\n{candidateContext}\n\n" +
                $"VACANCY FACTS:\n{vacancyContext}\n\n" +
                "Use ONLY verified candidate facts. If the question asks for information missing from the candidate profile " +
                "(such as unrecorded authorization, specific dates, or missing skills), set requiresManualInput=true and list the gaps in assumptionsOrMissingInfo.";

            const string systemInstruction =
                "You draft honest application screening answers strictly from verified facts and highlight any missing information requiring manual candidate confirmation.";

            try
            {
                using var doc = await ai.InvokeStructuredWorkflowAsync(
                    "ScreeningQuestion",
                    prompt,
                    systemInstruction,
                    AiPromptsAndSchemas.ApplicationQuestionSchema,
                    "medium",
                    ct);

                // Explicitly DO NOT persist AI-generated screening answers into CandidateProfile or JobApplication without user confirmation.
                return Results.Ok(new
                {
                    question = cleanQuestion,
                    jobApplicationId = application?.Id,
                    jobPostingId = job?.Id,
                    model = gemini.ConfiguredModel,
                    requiresUserConfirmation = true,
                    draft = doc.RootElement.Clone()
                });
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        app.MapPost("/api/v1/ai/outreach-draft", async (
            DraftOutreachRequest request,
            AppDbContext db,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.DraftType))
                throw new ArgumentException("DraftType is required.");

            if (request.JobApplicationId is null &&
                request.JobPostingId is null &&
                string.IsNullOrWhiteSpace(request.AdditionalContext))
            {
                throw new ArgumentException("Provide JobApplicationId, JobPostingId, or AdditionalContext.");
            }

            var (application, job) = await ResolveTargetContextAsync(db, request.JobApplicationId, request.JobPostingId, ct);
            var profile = await db.CandidateProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == 1, ct)
                ?? new CandidateProfile { Id = 1, WorkspaceId = db.CurrentWorkspaceId };

            var resume = await ResolveCandidateResumeAsync(db, application?.ResumeDocumentId, ct);
            var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, resume);
            var vacancyContext = job is not null ? AiAssistantService.BuildVacancyFactContext(job) : "null";

            var draftType = ValidationHelpers.SanitizeBounded(request.DraftType, 100);
            var recipientName = ValidationHelpers.SanitizeOptionalBounded(request.RecipientName, 200)
                ?? application?.RecruiterName
                ?? "Hiring Team";
            var extraContext = ValidationHelpers.SanitizeOptionalBounded(request.AdditionalContext, 2000) ?? "";

            var prompt =
                $"Draft a concise, professional '{draftType}' outreach message addressed to '{recipientName}'.\n" +
                $"Application Stage: {application?.Status ?? "N/A"}\n" +
                $"Additional Context: {extraContext}\n\n" +
                $"VERIFIED CANDIDATE FACTS:\n{candidateContext}\n\n" +
                $"VACANCY FACTS:\n{vacancyContext}\n\n" +
                "Ground every claim strictly in verified facts and list items the candidate should double-check in reviewChecklist.";

            const string systemInstruction =
                "You write concise, grounded recruiter and hiring outreach drafts for user review before sending.";

            try
            {
                using var doc = await ai.InvokeStructuredWorkflowAsync(
                    "OutreachDraft",
                    prompt,
                    systemInstruction,
                    AiPromptsAndSchemas.OutreachDraftSchema,
                    "medium",
                    ct);

                return Results.Ok(new
                {
                    draftType,
                    jobApplicationId = application?.Id,
                    jobPostingId = job?.Id,
                    model = gemini.ConfiguredModel,
                    requiresUserConfirmation = true,
                    draft = doc.RootElement.Clone()
                });
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        return app;
    }

    private static async Task<(JobApplication? Application, JobPosting? Job)> ResolveTargetContextAsync(
        AppDbContext db,
        Guid? applicationId,
        Guid? jobPostingId,
        CancellationToken ct)
    {
        JobApplication? application = null;
        JobPosting? job = null;

        if (applicationId is not null)
        {
            application = await db.JobApplications
                .AsNoTracking()
                .Include(x => x.JobPosting)
                .FirstOrDefaultAsync(x => x.Id == applicationId.Value, ct)
                ?? throw new KeyNotFoundException("Application not found.");

            if (jobPostingId is not null && jobPostingId.Value != application.JobPostingId)
                throw new ArgumentException("JobPostingId does not match the specified application.");

            job = application.JobPosting;
        }
        else if (jobPostingId is not null)
        {
            job = await db.JobPostings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == jobPostingId.Value, ct)
                ?? throw new KeyNotFoundException("Job posting not found.");
        }

        return (application, job);
    }

    private static async Task<ResumeDocument?> ResolveCandidateResumeAsync(
        AppDbContext db,
        Guid? preferredResumeId,
        CancellationToken ct)
    {
        if (preferredResumeId is not null)
        {
            var preferred = await db.ResumeDocuments
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == preferredResumeId.Value, ct);
            if (preferred is not null) return preferred;
        }

        return await db.ResumeDocuments
            .AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(ct);
    }
}
