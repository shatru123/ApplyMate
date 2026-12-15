using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record ResumeSummaryDto(
    Guid Id,
    string FileName,
    string ContentType,
    int SizeBytes,
    DateTime UploadedAtUtc,
    string VersionLabel,
    string? TargetRole,
    bool IsPrimary,
    string ParseStatus,
    string ParseSource,
    string? ParseWarning,
    string FileSha256);

public sealed record ResumeDetailDto(
    Guid Id,
    string FileName,
    string ContentType,
    int SizeBytes,
    DateTime UploadedAtUtc,
    string VersionLabel,
    string? TargetRole,
    bool IsPrimary,
    string ParseStatus,
    string ParseSource,
    string? ParseWarning,
    string FileSha256,
    string ExtractedText,
    JsonElement ParsedProfile,
    IReadOnlyList<CandidateSuggestion> Suggestions);

public sealed record ResumeUploadResponse(
    Guid ResumeId,
    string FileName,
    string VersionLabel,
    string? TargetRole,
    bool IsPrimary,
    string ParseStatus,
    string ParseSource,
    int ExtractedCharacters,
    string? Warning,
    ResumeParseResult ParsedProfile,
    int SuggestionsCreated,
    bool AppliedToProfile,
    CandidateProfileResponse Profile);

public sealed record ResumeDownloadResult(byte[] Bytes, string ContentType, string FileName);

/// <summary>
/// Manages uploaded resume versions, safe file storage, parsing suggestions, and tailored resume generation/export.
/// </summary>
public sealed class ResumeService
{
    private const int MaxFileSizeBytes = 10 * 1024 * 1024;
    private const int MaxStoredExtractedChars = 30_000;

    private readonly AppDbContext _db;
    private readonly IResumeProfileParser _parser;
    private readonly GeminiApiClient _gemini;
    private readonly AiAssistantService _ai;
    private readonly ResumeDocumentExporter _exporter;
    private readonly string _resumeRoot;
    private readonly ILogger<ResumeService>? _logger;

    public ResumeService(
        AppDbContext db,
        IResumeProfileParser parser,
        GeminiApiClient gemini,
        AiAssistantService ai,
        ResumeDocumentExporter exporter,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<ResumeService>? logger = null)
    {
        _db = db;
        _parser = parser;
        _gemini = gemini;
        _ai = ai;
        _exporter = exporter;
        _logger = logger;
        _resumeRoot = configuration["Storage:ResumePath"]
            ?? Path.Combine(environment.ContentRootPath, "data", "resumes");
        Directory.CreateDirectory(_resumeRoot);
    }

    public async Task<ResumeUploadResponse> UploadResumeAsync(
        IFormFile? file,
        string? versionLabel,
        string? targetRole,
        bool applyToProfile,
        bool? makePrimary,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new ArgumentException("Choose a non-empty resume file.");

        if (file.Length > MaxFileSizeBytes)
            throw new ArgumentException("Resume must be 10 MB or smaller.");

        var safeFileName = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(safeFileName))
            throw new ArgumentException("Resume file name is required.");

        var extension = Path.GetExtension(safeFileName).ToLowerInvariant();
        if (extension is not (".pdf" or ".docx"))
            throw new ArgumentException("Only PDF and DOCX files are supported.");

        var id = Guid.NewGuid();
        var workspaceDir = ValidationHelpers.EnsureSafePathInsideRoot(
            _resumeRoot,
            Path.Combine(_resumeRoot, _db.CurrentWorkspaceId.ToString("N")));
        Directory.CreateDirectory(workspaceDir);
        var storagePath = ValidationHelpers.EnsureSafePathInsideRoot(
            _resumeRoot,
            Path.Combine(workspaceDir, id + extension));

        string fileSha256;
        try
        {
            await using (var output = File.Create(storagePath))
            {
                await file.CopyToAsync(output, ct);
            }

            await using (var readStream = File.OpenRead(storagePath))
            {
                var hashBytes = await SHA256.HashDataAsync(readStream, ct);
                fileSha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
            }

            string extractedText;
            try
            {
                extractedText = ResumeTextExtractor.Extract(storagePath, extension);
            }
            catch (InvalidOperationException ex)
            {
                throw new ArgumentException(ex.Message, ex);
            }

            if (string.IsNullOrWhiteSpace(extractedText))
                throw new ArgumentException("No readable text was found. Scanned/image-only PDFs are not supported yet.");

            var parsed = await _parser.ParseAsync(extractedText, ct);

            var anyExisting = await _db.ResumeDocuments.AnyAsync(ct);
            var isPrimary = makePrimary ?? !anyExisting;
            if (isPrimary)
                await ClearPrimaryFlagsAsync(null, ct);

            var fallbackContentType = extension == ".pdf"
                ? "application/pdf"
                : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

            var effectiveLabel = string.IsNullOrWhiteSpace(versionLabel)
                ? Path.GetFileNameWithoutExtension(safeFileName)
                : versionLabel;
            if (string.IsNullOrWhiteSpace(effectiveLabel))
                effectiveLabel = "Uploaded Resume";

            var resume = new ResumeDocument
            {
                Id = id,
                FileName = ValidationHelpers.SanitizeBounded(safeFileName, 255),
                StoragePath = storagePath,
                ContentType = ValidationHelpers.SanitizeBounded(
                    string.IsNullOrWhiteSpace(file.ContentType) ? fallbackContentType : file.ContentType,
                    150),
                SizeBytes = checked((int)file.Length),
                ExtractedText = extractedText[..Math.Min(extractedText.Length, MaxStoredExtractedChars)],
                UploadedAtUtc = DateTime.UtcNow,
                VersionLabel = ValidationHelpers.SanitizeBounded(effectiveLabel, 120),
                TargetRole = ValidationHelpers.SanitizeOptionalBounded(targetRole, 200),
                IsPrimary = isPrimary,
                ParseStatus = "Completed",
                ParseSource = ValidationHelpers.SanitizeBounded(parsed.ParseSource, 40),
                ParseWarning = ValidationHelpers.SanitizeOptionalBounded(parsed.Warning, 1000),
                ParsedProfileJson = JsonSerializer.Serialize(parsed),
                FileSha256 = fileSha256
            };

            _db.ResumeDocuments.Add(resume);

            var profile = await LoadOrCreateTrackedProfileAsync(ct);
            var suggestionsCreated = await HandleParsedProfileAsync(
                profile,
                resume.Id,
                parsed,
                applyToProfile,
                ct);

            await _db.SaveChangesAsync(ct);

            var pendingCount = await _db.CandidateSuggestions.CountAsync(x => x.Status == "Pending", ct);
            return new ResumeUploadResponse(
                resume.Id,
                resume.FileName,
                resume.VersionLabel,
                resume.TargetRole,
                resume.IsPrimary,
                resume.ParseStatus,
                resume.ParseSource,
                extractedText.Length,
                parsed.Warning,
                parsed,
                suggestionsCreated,
                applyToProfile,
                ProfileService.ToResponse(profile, pendingCount));
        }
        catch
        {
            TryDeleteFile(storagePath);
            throw;
        }
    }

    public async Task<IReadOnlyList<ResumeSummaryDto>> GetResumesAsync(CancellationToken ct)
    {
        return await _db.ResumeDocuments
            .AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .Select(x => new ResumeSummaryDto(
                x.Id,
                x.FileName,
                x.ContentType,
                x.SizeBytes,
                x.UploadedAtUtc,
                x.VersionLabel,
                x.TargetRole,
                x.IsPrimary,
                x.ParseStatus,
                x.ParseSource,
                x.ParseWarning,
                x.FileSha256))
            .ToListAsync(ct);
    }

    public async Task<ResumeDetailDto> GetResumeAsync(Guid id, CancellationToken ct)
    {
        var resume = await _db.ResumeDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (resume is null)
            throw new KeyNotFoundException($"Resume document '{id}' was not found.");

        var suggestions = await _db.CandidateSuggestions
            .AsNoTracking()
            .Where(x => x.ResumeDocumentId == id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        return ToDetailDto(resume, suggestions);
    }

    public async Task<ResumeDownloadResult> DownloadResumeAsync(Guid id, CancellationToken ct)
    {
        var resume = await _db.ResumeDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (resume is null)
            throw new KeyNotFoundException($"Resume document '{id}' was not found.");

        var safePath = ValidationHelpers.EnsureSafePathInsideRoot(_resumeRoot, resume.StoragePath);
        if (!File.Exists(safePath))
            throw new KeyNotFoundException("Resume file could not be found in storage.");

        var bytes = await File.ReadAllBytesAsync(safePath, ct);
        var contentType = string.IsNullOrWhiteSpace(resume.ContentType)
            ? "application/octet-stream"
            : resume.ContentType;

        return new ResumeDownloadResult(bytes, contentType, resume.FileName);
    }

    public async Task<ResumeSummaryDto> UpdateMetadataAsync(
        Guid id,
        UpdateResumeMetadataRequest request,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Metadata update payload is required.");

        var resume = await _db.ResumeDocuments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (resume is null)
            throw new KeyNotFoundException($"Resume document '{id}' was not found.");

        if (request.VersionLabel is not null)
        {
            if (string.IsNullOrWhiteSpace(request.VersionLabel))
                throw new ArgumentException("VersionLabel must not be empty.");
            resume.VersionLabel = ValidationHelpers.SanitizeBounded(request.VersionLabel, 120);
        }

        if (request.TargetRole is not null)
            resume.TargetRole = ValidationHelpers.SanitizeOptionalBounded(request.TargetRole, 200);

        if (request.IsPrimary is true)
        {
            await ClearPrimaryFlagsAsync(id, ct);
            resume.IsPrimary = true;
        }
        else if (request.IsPrimary is false)
        {
            resume.IsPrimary = false;
        }

        await _db.SaveChangesAsync(ct);
        return ToSummaryDto(resume);
    }

    public async Task<ResumeDetailDto> ReparseResumeAsync(Guid id, bool applyToProfile, CancellationToken ct)
    {
        var resume = await _db.ResumeDocuments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (resume is null)
            throw new KeyNotFoundException($"Resume document '{id}' was not found.");

        var textToParse = resume.ExtractedText;
        if (!string.IsNullOrWhiteSpace(resume.StoragePath))
        {
            var safePath = ValidationHelpers.EnsureSafePathInsideRoot(_resumeRoot, resume.StoragePath);
            if (File.Exists(safePath))
            {
                var extension = Path.GetExtension(resume.FileName).ToLowerInvariant();
                if (extension is ".pdf" or ".docx")
                {
                    textToParse = ResumeTextExtractor.Extract(safePath, extension);
                    resume.ExtractedText = textToParse[..Math.Min(textToParse.Length, MaxStoredExtractedChars)];
                }
            }
        }

        if (string.IsNullOrWhiteSpace(textToParse))
            throw new InvalidOperationException("No readable text is available for this resume.");

        var parsed = await _parser.ParseAsync(textToParse, ct);
        resume.ParseStatus = "Completed";
        resume.ParseSource = ValidationHelpers.SanitizeBounded(parsed.ParseSource, 40);
        resume.ParseWarning = ValidationHelpers.SanitizeOptionalBounded(parsed.Warning, 1000);
        resume.ParsedProfileJson = JsonSerializer.Serialize(parsed);

        var profile = await LoadOrCreateTrackedProfileAsync(ct);
        await HandleParsedProfileAsync(profile, resume.Id, parsed, applyToProfile, ct);
        await _db.SaveChangesAsync(ct);

        var suggestions = await _db.CandidateSuggestions
            .AsNoTracking()
            .Where(x => x.ResumeDocumentId == id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        return ToDetailDto(resume, suggestions);
    }

    public async Task DeleteResumeAsync(Guid id, CancellationToken ct)
    {
        var resume = await _db.ResumeDocuments.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (resume is null)
            throw new KeyNotFoundException($"Resume document '{id}' was not found.");

        var wasPrimary = resume.IsPrimary;
        var storagePath = resume.StoragePath;

        if (!string.IsNullOrWhiteSpace(storagePath))
        {
            var safePath = ValidationHelpers.EnsureSafePathInsideRoot(_resumeRoot, storagePath);
            TryDeleteFile(safePath);
        }

        _db.ResumeDocuments.Remove(resume);

        if (wasPrimary)
        {
            var replacement = await _db.ResumeDocuments
                .Where(x => x.Id != id)
                .OrderByDescending(x => x.UploadedAtUtc)
                .FirstOrDefaultAsync(ct);

            if (replacement is not null)
                replacement.IsPrimary = true;
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<TailoredResume> CreateTailoredResumeAsync(
        CreateTailoredResumeRequest request,
        CancellationToken ct)
    {
        if (request is null || request.JobPostingId == Guid.Empty)
            throw new ArgumentException("A valid JobPostingId is required.");

        var job = await _db.JobPostings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.JobPostingId, ct);

        if (job is null)
            throw new KeyNotFoundException($"Job posting '{request.JobPostingId}' was not found.");

        ResumeDocument? sourceResume = null;
        if (request.SourceResumeDocumentId is { } sourceId)
        {
            sourceResume = await _db.ResumeDocuments
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == sourceId, ct);

            if (sourceResume is null)
                throw new ArgumentException($"Selected source resume '{sourceId}' does not exist.");
        }
        else
        {
            sourceResume = await _db.ResumeDocuments
                .AsNoTracking()
                .OrderByDescending(x => x.IsPrimary)
                .ThenByDescending(x => x.UploadedAtUtc)
                .FirstOrDefaultAsync(ct);
        }

        var profile = await _db.CandidateProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        var gapReport = ComputeSkillAndExperienceGaps(profile, job);
        var (vacancyJson, improvementsJson, contentJson, renderedMarkdown) =
            await BuildTailoredArtifactsAsync(profile, job, sourceResume, gapReport, ct);

        var now = DateTime.UtcNow;
        var tailored = new TailoredResume
        {
            Id = Guid.NewGuid(),
            JobPostingId = job.Id,
            SourceResumeDocumentId = sourceResume?.Id,
            Title = ValidationHelpers.SanitizeBounded($"{job.Title} - {job.Company}", 300),
            TargetRole = ValidationHelpers.SanitizeBounded(job.Title, 300),
            Company = ValidationHelpers.SanitizeBounded(job.Company, 300),
            VacancyAnalysisJson = vacancyJson,
            ImprovementSuggestionsJson = improvementsJson,
            ContentJson = contentJson,
            RenderedMarkdown = renderedMarkdown,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.TailoredResumes.Add(tailored);
        await _db.SaveChangesAsync(ct);
        tailored.JobPosting = job;
        return tailored;
    }

    public async Task<IReadOnlyList<TailoredResume>> GetTailoredResumesAsync(
        Guid? jobPostingId,
        CancellationToken ct)
    {
        var query = _db.TailoredResumes
            .AsNoTracking()
            .Include(x => x.JobPosting)
            .AsQueryable();

        if (jobPostingId is { } id && id != Guid.Empty)
            query = query.Where(x => x.JobPostingId == id);

        return await query
            .OrderByDescending(x => x.UpdatedAtUtc)
            .ToListAsync(ct);
    }

    public async Task<TailoredResume> GetTailoredResumeAsync(Guid id, CancellationToken ct)
    {
        var tailored = await _db.TailoredResumes
            .AsNoTracking()
            .Include(x => x.JobPosting)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (tailored is null)
            throw new KeyNotFoundException($"Tailored resume '{id}' was not found.");

        return tailored;
    }

    public async Task<TailoredResume> UpdateTailoredResumeAsync(
        Guid id,
        UpdateTailoredResumeRequest request,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Update payload is required.");

        var tailored = await _db.TailoredResumes
            .Include(x => x.JobPosting)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (tailored is null)
            throw new KeyNotFoundException($"Tailored resume '{id}' was not found.");

        if (request.Title is not null)
        {
            if (string.IsNullOrWhiteSpace(request.Title))
                throw new ArgumentException("Title must not be empty.");
            tailored.Title = ValidationHelpers.SanitizeBounded(request.Title, 300);
        }

        if (request.ContentJson is not null)
        {
            if (!ValidationHelpers.IsJsonObject(request.ContentJson))
                throw new ArgumentException("ContentJson must be a valid JSON object.");
            tailored.ContentJson = request.ContentJson;

            if (request.RenderedMarkdown is null)
            {
                var profile = await _db.CandidateProfiles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == 1, ct)
                    ?? new CandidateProfile { Id = 1 };
                tailored.RenderedMarkdown = RenderMarkdownSafe(request.ContentJson, profile, tailored.RenderedMarkdown);
            }
        }

        if (request.RenderedMarkdown is not null)
            tailored.RenderedMarkdown = request.RenderedMarkdown.Trim();

        tailored.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return tailored;
    }

    public async Task DeleteTailoredResumeAsync(Guid id, CancellationToken ct)
    {
        var tailored = await _db.TailoredResumes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (tailored is null)
            throw new KeyNotFoundException($"Tailored resume '{id}' was not found.");

        _db.TailoredResumes.Remove(tailored);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<ResumeDownloadResult> ExportTailoredResumeAsync(
        Guid id,
        string? format,
        CancellationToken ct)
    {
        var tailored = await _db.TailoredResumes
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (tailored is null)
            throw new KeyNotFoundException($"Tailored resume '{id}' was not found.");

        var normalizedFormat = string.IsNullOrWhiteSpace(format)
            ? "pdf"
            : format.Trim().ToLowerInvariant();

        if (normalizedFormat is not ("docx" or "pdf"))
            throw new ArgumentException("Export format must be 'docx' or 'pdf'.");

        var profile = await _db.CandidateProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        byte[] bytes;
        string contentType;
        if (normalizedFormat == "docx")
        {
            bytes = _exporter.ExportDocx(tailored, profile);
            contentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        }
        else
        {
            bytes = _exporter.ExportPdf(tailored, profile);
            contentType = "application/pdf";
        }

        var downloadFileName = BuildSafeExportFileName(tailored, profile, normalizedFormat);
        return new ResumeDownloadResult(bytes, contentType, downloadFileName);
    }

    private async Task<(string VacancyJson, string ImprovementsJson, string ContentJson, string Markdown)>
        BuildTailoredArtifactsAsync(
            CandidateProfile profile,
            JobPosting job,
            ResumeDocument? sourceResume,
            VacancyGapReport gapReport,
            CancellationToken ct)
    {
        if (_gemini.IsConfigured)
        {
            try
            {
                var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, sourceResume);
                var vacancyContext = AiAssistantService.BuildVacancyFactContext(job);

                using var vacancyDoc = await _ai.InvokeStructuredWorkflowAsync(
                    "VacancyAnalysis",
                    $"""
                    Analyze this job posting and extract structured requirements strictly from the provided vacancy data.

                    Job Posting (JSON):
                    {vacancyContext}
                    """,
                    "Extract role requirements, skills, seniority, and uncertainties strictly from the job posting.",
                    AiPromptsAndSchemas.VacancyAnalysisSchema,
                    "low",
                    ct);

                var vacancyAnalysisJson = vacancyDoc.RootElement.GetRawText();

                using var improvementDoc = await _ai.InvokeStructuredWorkflowAsync(
                    "ResumeImprovement",
                    $"""
                    Compare the verified candidate facts against the job posting and suggest grounded improvements.
                    Never fabricate missing experience or skills; highlight gaps under `missingEvidenceWarnings` and mark unverified rewrites with `requiresCandidateConfirmation: true`.

                    Candidate Facts (JSON):
                    {candidateContext}

                    Vacancy Analysis (JSON):
                    {vacancyAnalysisJson}
                    """,
                    "Provide grounded, honest resume tailoring recommendations without inventing facts.",
                    AiPromptsAndSchemas.ResumeImprovementSchema,
                    "low",
                    ct);

                using var tailoredDoc = await _ai.InvokeStructuredWorkflowAsync(
                    "TailoredResume",
                    $"""
                    Tailor the candidate's resume for this target vacancy using ONLY facts verified in the candidate context.
                    Reorder existing verified skills, experience bullets, and projects to emphasize alignment with the job.
                    NEVER add missing skills ({string.Join(", ", gapReport.MissingRequiredSkills)}) to `prioritizedSkills` unless explicitly verified in the candidate context.
                    List missing job requirements in `missingRequirementsWarnings`.

                    Candidate Facts (JSON):
                    {candidateContext}

                    Vacancy Analysis (JSON):
                    {vacancyAnalysisJson}
                    """,
                    "Tailor resume content strictly from verified candidate facts. Never fabricate experience, skills, titles, or metrics.",
                    AiPromptsAndSchemas.TailoredResumeSchema,
                    "medium",
                    ct);

                var tailoredNormalized = NormalizeAiTailoredContent(tailoredDoc.RootElement, profile, gapReport);
                var contentJson = JsonSerializer.Serialize(tailoredNormalized, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var improvementsJson = ExtractCombinedImprovementsJson(improvementDoc.RootElement, tailoredNormalized.ImprovementSuggestions);
                var markdown = RenderMarkdownSafe(contentJson, profile, "");

                return (vacancyAnalysisJson, improvementsJson, contentJson, markdown);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is GeminiApiException or JsonException)
            {
                var safeReason = ex is GeminiApiException gex ? gex.Category.ToString() : "InvalidJson";
                _logger?.LogWarning("Gemini tailoring failed ({Reason}); building deterministic grounded tailored resume.", safeReason);
                return BuildDeterministicTailoredArtifacts(
                    profile,
                    job,
                    gapReport,
                    $"AI tailoring was unavailable ({safeReason}); generated deterministic grounded resume ordering.");
            }
        }

        return BuildDeterministicTailoredArtifacts(
            profile,
            job,
            gapReport,
            "Gemini API key is not configured; generated deterministic grounded resume from verified profile facts.");
    }

    private static (string VacancyJson, string ImprovementsJson, string ContentJson, string Markdown)
        BuildDeterministicTailoredArtifacts(
            CandidateProfile profile,
            JobPosting job,
            VacancyGapReport gapReport,
            string modeNote)
    {
        var vacancyObj = new
        {
            roleSummary = $"{job.Title} at {job.Company}" + (string.IsNullOrWhiteSpace(job.Location) ? "" : $" ({job.Location})"),
            seniorityLevel = string.IsNullOrWhiteSpace(job.ExperienceLevel) ? "Unspecified" : job.ExperienceLevel,
            minYearsExperience = job.MinYearsExperience ?? 0,
            requiredSkills = gapReport.RequiredSkills,
            preferredSkills = gapReport.PreferredSkills,
            keyResponsibilities = Array.Empty<string>(),
            uncertaintiesOrAmbiguities = gapReport.RequiredSkills.Count == 0
                ? new[] { "No structured required skills were listed; inspect the full job description manually." }
                : Array.Empty<string>()
        };

        var jobKeywords = new HashSet<string>(gapReport.AllJobSkills, StringComparer.OrdinalIgnoreCase);
        foreach (var token in job.Title.Split([' ', '/', ',', '-', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length >= 3)
                jobKeywords.Add(token);
        }

        // Only reorder existing verified skills; never inject missing skills.
        var prioritizedSkills = profile.Skills
            .OrderByDescending(s => jobKeywords.Contains(s))
            .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var parsedEmployment = ParseEmploymentForTailoring(profile.EmploymentHistoryJson, jobKeywords);
        var parsedProjects = ParseProjectsForTailoring(profile.ProjectsJson, jobKeywords);

        var suggestions = new List<string> { modeNote };
        if (gapReport.MatchedSkills.Count > 0)
            suggestions.Add($"Emphasize verified matched skills prominently: {string.Join(", ", gapReport.MatchedSkills)}.");
        if (string.IsNullOrWhiteSpace(profile.Headline))
            suggestions.Add("Add a verified professional headline to your candidate profile.");
        if (string.IsNullOrWhiteSpace(profile.Summary))
            suggestions.Add("Add a verified professional summary tailored to your core experience.");
        if (parsedEmployment.Count == 0)
            suggestions.Add("Add verified employment history entries before exporting.");

        var warnings = new List<string>();
        if (gapReport.MissingRequiredSkills.Count > 0)
            warnings.Add($"Unverified or missing required skills from profile: {string.Join(", ", gapReport.MissingRequiredSkills)}.");
        if (gapReport.MissingPreferredSkills.Count > 0)
            warnings.Add($"Preferred skills not currently listed on profile: {string.Join(", ", gapReport.MissingPreferredSkills)}.");
        if (job.MinYearsExperience is > 0 && profile.YearsExperience > 0 && profile.YearsExperience < job.MinYearsExperience.Value)
            warnings.Add($"Job requests {job.MinYearsExperience.Value:0.#}+ years experience; profile lists {profile.YearsExperience:0.#} years.");

        var structuredImprovements = suggestions
            .Select(s => new
            {
                section = "General",
                currentObservation = "Deterministic profile alignment check",
                suggestedImprovement = s,
                requiresCandidateConfirmation = true
            })
            .ToList();

        var contentObj = new
        {
            headline = profile.Headline,
            tailoredSummary = profile.Summary,
            prioritizedSkills,
            highlightedExperience = parsedEmployment,
            highlightedProjects = parsedProjects,
            improvementSuggestions = suggestions,
            missingRequirementsWarnings = warnings
        };

        var contentJson = JsonSerializer.Serialize(contentObj);
        var markdown = RenderMarkdownSafe(contentJson, profile, "");

        return (
            JsonSerializer.Serialize(vacancyObj),
            JsonSerializer.Serialize(structuredImprovements),
            contentJson,
            markdown);
    }

    private static TailoredContentPayload NormalizeAiTailoredContent(
        JsonElement root,
        CandidateProfile profile,
        VacancyGapReport gapReport)
    {
        var headline = ReadString(root, "headline");
        if (string.IsNullOrWhiteSpace(headline))
            headline = profile.Headline;

        var summary = ReadString(root, "tailoredSummary");
        if (string.IsNullOrWhiteSpace(summary))
            summary = profile.Summary;

        // Grounding guard: keep only skills that already exist in verified profile skills when profile has skills.
        var aiSkills = ReadStringList(root, "prioritizedSkills");
        List<string> prioritizedSkills;
        if (profile.Skills.Count > 0)
        {
            var verifiedSet = new HashSet<string>(profile.Skills, StringComparer.OrdinalIgnoreCase);
            prioritizedSkills = aiSkills.Where(verifiedSet.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var verified in profile.Skills)
            {
                if (!prioritizedSkills.Contains(verified, StringComparer.OrdinalIgnoreCase))
                    prioritizedSkills.Add(verified);
            }
        }
        else
        {
            prioritizedSkills = aiSkills;
        }

        var highlightedExp = new List<TailoredExperiencePayload>();
        if (root.TryGetProperty("highlightedExperience", out var expProp) && expProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in expProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                highlightedExp.Add(new TailoredExperiencePayload(
                    ReadString(item, "company"),
                    ReadString(item, "title"),
                    ReadString(item, "period"),
                    ReadStringList(item, "bullets")));
            }
        }

        var highlightedProjects = ReadStringList(root, "highlightedProjects");
        var improvementSuggestions = ReadStringList(root, "improvementSuggestions");
        var warnings = ReadStringList(root, "missingRequirementsWarnings");

        if (gapReport.MissingRequiredSkills.Count > 0)
        {
            var gapMsg = $"Missing required skills in verified profile: {string.Join(", ", gapReport.MissingRequiredSkills)}.";
            if (!warnings.Any(w => w.Contains("Missing required skills", StringComparison.OrdinalIgnoreCase)))
                warnings.Add(gapMsg);
        }

        return new TailoredContentPayload(
            headline,
            summary,
            prioritizedSkills,
            highlightedExp,
            highlightedProjects,
            improvementSuggestions,
            warnings);
    }

    private static string ExtractCombinedImprovementsJson(JsonElement improvementRoot, List<string> extraSuggestions)
    {
        var items = new List<object>();

        var summaryRec = ReadString(improvementRoot, "summaryRecommendation");
        if (!string.IsNullOrWhiteSpace(summaryRec))
        {
            items.Add(new
            {
                section = "Summary",
                currentObservation = "Summary alignment check",
                suggestedImprovement = summaryRec,
                requiresCandidateConfirmation = true
            });
        }

        if (improvementRoot.TryGetProperty("bulletImprovements", out var bulletsProp) && bulletsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in bulletsProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                items.Add(new
                {
                    section = ReadString(item, "section"),
                    currentObservation = ReadString(item, "currentObservation"),
                    suggestedImprovement = ReadString(item, "suggestedImprovement"),
                    requiresCandidateConfirmation = !item.TryGetProperty("requiresCandidateConfirmation", out var reqProp) || reqProp.ValueKind != JsonValueKind.False
                });
            }
        }

        foreach (var warning in ReadStringList(improvementRoot, "missingEvidenceWarnings"))
        {
            items.Add(new
            {
                section = "EvidenceGap",
                currentObservation = "Missing verified evidence in profile",
                suggestedImprovement = warning,
                requiresCandidateConfirmation = true
            });
        }

        foreach (var extra in extraSuggestions)
        {
            items.Add(new
            {
                section = "Tailoring",
                currentObservation = "Tailoring note",
                suggestedImprovement = extra,
                requiresCandidateConfirmation = true
            });
        }

        return JsonSerializer.Serialize(items);
    }

    private async Task<int> HandleParsedProfileAsync(
        CandidateProfile profile,
        Guid resumeId,
        ResumeParseResult parsed,
        bool applyToProfile,
        CancellationToken ct)
    {
        if (applyToProfile)
        {
            ApplyParsedFieldsDirectly(profile, parsed);
            return 0;
        }

        var existingPending = await _db.CandidateSuggestions
            .Where(x => x.Status == "Pending")
            .Select(x => new { x.FieldName, x.SuggestedValueJson })
            .ToListAsync(ct);

        var existingKeys = existingPending
            .Select(x => $"{x.FieldName.ToLowerInvariant()}::{x.SuggestedValueJson}")
            .ToHashSet(StringComparer.Ordinal);

        var created = 0;

        void TryQueueSuggestion(string fieldName, string? suggestedJson, bool isDifferent, string rationale)
        {
            if (!isDifferent || string.IsNullOrWhiteSpace(suggestedJson))
                return;

            var dedupeKey = $"{fieldName.ToLowerInvariant()}::{suggestedJson}";
            if (!existingKeys.Add(dedupeKey))
                return;

            _db.CandidateSuggestions.Add(new CandidateSuggestion
            {
                ResumeDocumentId = resumeId,
                FieldName = fieldName,
                SuggestedValueJson = suggestedJson,
                Rationale = ValidationHelpers.SanitizeBounded(rationale, 1000),
                ConfidenceNote = ValidationHelpers.SanitizeBounded(
                    parsed.ParseSource == "Gemini"
                        ? "Extracted via Gemini from uploaded resume. Verify before approving."
                        : "Extracted deterministically from uploaded resume. Verify before approving.",
                    500),
                Status = "Pending",
                CreatedAtUtc = DateTime.UtcNow
            });
            created++;
        }

        if (!string.IsNullOrWhiteSpace(parsed.FullName))
        {
            TryQueueSuggestion(
                "fullName",
                JsonSerializer.Serialize(parsed.FullName),
                !string.Equals(profile.FullName.Trim(), parsed.FullName.Trim(), StringComparison.Ordinal),
                "Candidate name extracted from uploaded resume.");
        }

        if (!string.IsNullOrWhiteSpace(parsed.Email) && ValidationHelpers.IsValidOptionalEmail(parsed.Email))
        {
            TryQueueSuggestion(
                "email",
                JsonSerializer.Serialize(parsed.Email),
                !string.Equals(profile.Email.Trim(), parsed.Email.Trim(), StringComparison.OrdinalIgnoreCase),
                "Email address extracted from uploaded resume.");
        }

        if (!string.IsNullOrWhiteSpace(parsed.Phone))
        {
            TryQueueSuggestion(
                "phone",
                JsonSerializer.Serialize(parsed.Phone),
                !string.Equals(profile.Phone.Trim(), parsed.Phone.Trim(), StringComparison.Ordinal),
                "Phone number extracted from uploaded resume.");
        }

        if (!string.IsNullOrWhiteSpace(parsed.Headline))
        {
            TryQueueSuggestion(
                "headline",
                JsonSerializer.Serialize(parsed.Headline),
                !string.Equals(profile.Headline.Trim(), parsed.Headline.Trim(), StringComparison.Ordinal),
                "Headline extracted from uploaded resume.");
        }

        if (!string.IsNullOrWhiteSpace(parsed.Summary))
        {
            TryQueueSuggestion(
                "summary",
                JsonSerializer.Serialize(parsed.Summary),
                !string.Equals(profile.Summary.Trim(), parsed.Summary.Trim(), StringComparison.Ordinal),
                "Professional summary extracted from uploaded resume.");
        }

        if (parsed.YearsExperience > 0)
        {
            TryQueueSuggestion(
                "yearsExperience",
                JsonSerializer.Serialize(parsed.YearsExperience),
                Math.Abs(profile.YearsExperience - parsed.YearsExperience) >= 0.1,
                "Years of experience extracted from uploaded resume.");
        }

        if (parsed.Skills.Count > 0)
        {
            var skillsDifferent = !AreStringSetsEqual(profile.Skills, parsed.Skills);
            TryQueueSuggestion(
                "skills",
                JsonSerializer.Serialize(parsed.Skills),
                skillsDifferent,
                $"Detected {parsed.Skills.Count} skills in uploaded resume.");
        }

        if (parsed.Locations.Count > 0)
        {
            TryQueueSuggestion(
                "locations",
                JsonSerializer.Serialize(parsed.Locations),
                !AreStringSetsEqual(profile.Locations, parsed.Locations),
                "Locations extracted from uploaded resume.");
        }

        if (parsed.PreferredJobTitles is { Count: > 0 })
        {
            TryQueueSuggestion(
                "preferredJobTitles",
                JsonSerializer.Serialize(parsed.PreferredJobTitles),
                !AreStringSetsEqual(profile.PreferredJobTitles, parsed.PreferredJobTitles),
                "Target job titles extracted from uploaded resume.");
        }

        if (HasJsonArrayItems(parsed.EmploymentHistoryJson))
        {
            TryQueueSuggestion(
                "employmentHistory",
                parsed.EmploymentHistoryJson,
                !string.Equals(profile.EmploymentHistoryJson.Trim(), parsed.EmploymentHistoryJson.Trim(), StringComparison.Ordinal),
                "Employment history entries extracted from uploaded resume.");
        }

        if (HasJsonArrayItems(parsed.EducationJson))
        {
            TryQueueSuggestion(
                "education",
                parsed.EducationJson,
                !string.Equals(profile.EducationJson.Trim(), parsed.EducationJson.Trim(), StringComparison.Ordinal),
                "Education entries extracted from uploaded resume.");
        }

        if (HasJsonArrayItems(parsed.ProjectsJson))
        {
            TryQueueSuggestion(
                "projects",
                parsed.ProjectsJson,
                !string.Equals(profile.ProjectsJson.Trim(), parsed.ProjectsJson.Trim(), StringComparison.Ordinal),
                "Project entries extracted from uploaded resume.");
        }

        if (HasJsonArrayItems(parsed.AchievementsJson))
        {
            TryQueueSuggestion(
                "achievements",
                parsed.AchievementsJson,
                !string.Equals(profile.AchievementsJson.Trim(), parsed.AchievementsJson.Trim(), StringComparison.Ordinal),
                "Achievements extracted from uploaded resume.");
        }

        if (HasJsonArrayItems(parsed.CertificationsJson))
        {
            TryQueueSuggestion(
                "certifications",
                parsed.CertificationsJson,
                !string.Equals(profile.CertificationsJson.Trim(), parsed.CertificationsJson.Trim(), StringComparison.Ordinal),
                "Certifications extracted from uploaded resume.");
        }

        return created;
    }

    private static void ApplyParsedFieldsDirectly(CandidateProfile profile, ResumeParseResult parsed)
    {
        if (!string.IsNullOrWhiteSpace(parsed.FullName))
            profile.FullName = ValidationHelpers.SanitizeBounded(parsed.FullName, 200);

        if (!string.IsNullOrWhiteSpace(parsed.Email) && ValidationHelpers.IsValidOptionalEmail(parsed.Email))
            profile.Email = ValidationHelpers.SanitizeBounded(parsed.Email, 254);

        if (!string.IsNullOrWhiteSpace(parsed.Phone))
            profile.Phone = ValidationHelpers.SanitizeBounded(parsed.Phone, 50);

        if (!string.IsNullOrWhiteSpace(parsed.Headline))
            profile.Headline = ValidationHelpers.SanitizeBounded(parsed.Headline, 300);

        if (!string.IsNullOrWhiteSpace(parsed.Summary))
            profile.Summary = ValidationHelpers.SanitizeBounded(parsed.Summary, 4000);

        if (parsed.YearsExperience is > 0 and <= 80)
            profile.YearsExperience = Math.Round(parsed.YearsExperience, 1);

        if (parsed.Skills.Count > 0)
            profile.Skills = ValidationHelpers.NormalizeStringList(parsed.Skills, 150, 100);

        if (parsed.Locations.Count > 0)
            profile.Locations = ValidationHelpers.NormalizeStringList(parsed.Locations, 50, 120);

        if (parsed.PreferredJobTitles is { Count: > 0 })
            profile.PreferredJobTitles = ValidationHelpers.NormalizeStringList(parsed.PreferredJobTitles, 50, 120);

        if (ValidationHelpers.IsJsonArray(parsed.EmploymentHistoryJson) && HasJsonArrayItems(parsed.EmploymentHistoryJson))
            profile.EmploymentHistoryJson = parsed.EmploymentHistoryJson;

        if (ValidationHelpers.IsJsonArray(parsed.EducationJson) && HasJsonArrayItems(parsed.EducationJson))
            profile.EducationJson = parsed.EducationJson;

        if (ValidationHelpers.IsJsonArray(parsed.ProjectsJson) && HasJsonArrayItems(parsed.ProjectsJson))
            profile.ProjectsJson = parsed.ProjectsJson;

        if (ValidationHelpers.IsJsonArray(parsed.AchievementsJson) && HasJsonArrayItems(parsed.AchievementsJson))
            profile.AchievementsJson = parsed.AchievementsJson;

        if (ValidationHelpers.IsJsonArray(parsed.CertificationsJson) && HasJsonArrayItems(parsed.CertificationsJson))
            profile.CertificationsJson = parsed.CertificationsJson;

        profile.UpdatedAtUtc = DateTime.UtcNow;
    }

    private async Task<CandidateProfile> LoadOrCreateTrackedProfileAsync(CancellationToken ct)
    {
        var profile = await _db.CandidateProfiles.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (profile is null)
        {
            profile = new CandidateProfile { Id = 1, WorkspaceId = _db.CurrentWorkspaceId, UpdatedAtUtc = DateTime.UtcNow };
            _db.CandidateProfiles.Add(profile);
        }
        return profile;
    }

    private async Task ClearPrimaryFlagsAsync(Guid? excludeId, CancellationToken ct)
    {
        var currentPrimaries = await _db.ResumeDocuments
            .Where(x => x.IsPrimary && (excludeId == null || x.Id != excludeId.Value))
            .ToListAsync(ct);

        foreach (var item in currentPrimaries)
            item.IsPrimary = false;
    }

    private static VacancyGapReport ComputeSkillAndExperienceGaps(CandidateProfile profile, JobPosting job)
    {
        var required = ValidationHelpers.NormalizeStringList(job.Skills, 100, 100);
        var preferred = ValidationHelpers.NormalizeStringList(job.PreferredSkills, 100, 100);
        var allJobSkills = ValidationHelpers.NormalizeStringList(required.Concat(preferred), 150, 100);

        var profileSkillSet = new HashSet<string>(profile.Skills, StringComparer.OrdinalIgnoreCase);
        var matchedRequired = required.Where(profileSkillSet.Contains).ToList();
        var missingRequired = required.Where(s => !profileSkillSet.Contains(s)).ToList();
        var missingPreferred = preferred.Where(s => !profileSkillSet.Contains(s)).ToList();
        var matchedAll = allJobSkills.Where(profileSkillSet.Contains).ToList();

        return new VacancyGapReport(
            required,
            preferred,
            allJobSkills,
            matchedAll,
            missingRequired,
            missingPreferred);
    }

    private static List<object> ParseEmploymentForTailoring(string? employmentJson, HashSet<string> jobKeywords)
    {
        if (string.IsNullOrWhiteSpace(employmentJson))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(employmentJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var entries = new List<(int Relevance, object Payload)>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var company = ReadString(item, "company");
                var title = ReadString(item, "title");
                var start = ReadString(item, "startDate");
                var end = ReadString(item, "endDate");
                var period = !string.IsNullOrWhiteSpace(start) || !string.IsNullOrWhiteSpace(end)
                    ? string.Join(" - ", new[] { start, end }.Where(s => !string.IsNullOrWhiteSpace(s)))
                    : ReadString(item, "period");

                var bullets = ReadStringList(item, "responsibilities");
                bullets.AddRange(ReadStringList(item, "achievements"));
                if (bullets.Count == 0)
                    bullets.AddRange(ReadStringList(item, "bullets"));

                var orderedBullets = bullets
                    .Distinct(StringComparer.Ordinal)
                    .OrderByDescending(b => CountKeywordHits(b, jobKeywords))
                    .ToList();

                var relevance = CountKeywordHits(title, jobKeywords) * 2 +
                                orderedBullets.Sum(b => CountKeywordHits(b, jobKeywords));

                entries.Add((relevance, new
                {
                    company,
                    title,
                    period,
                    bullets = orderedBullets
                }));
            }

            return entries
                .OrderByDescending(e => e.Relevance)
                .Select(e => e.Payload)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> ParseProjectsForTailoring(string? projectsJson, HashSet<string> jobKeywords)
    {
        if (string.IsNullOrWhiteSpace(projectsJson))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(projectsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var items = new List<(int Relevance, string Text)>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                        items.Add((CountKeywordHits(text, jobKeywords), text));
                    continue;
                }
                if (item.ValueKind != JsonValueKind.Object) continue;

                var name = ReadString(item, "name");
                var desc = ReadString(item, "description");
                var techs = ReadStringList(item, "technologies");
                var formatted = string.IsNullOrWhiteSpace(name) ? desc : $"{name}: {desc}".TrimEnd(':', ' ');
                if (techs.Count > 0)
                    formatted = $"{formatted} ({string.Join(", ", techs)})".Trim();

                if (!string.IsNullOrWhiteSpace(formatted))
                {
                    var hits = CountKeywordHits(formatted, jobKeywords) + techs.Count(jobKeywords.Contains);
                    items.Add((hits, formatted));
                }
            }

            return items
                .OrderByDescending(x => x.Relevance)
                .Select(x => x.Text)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static int CountKeywordHits(string text, HashSet<string> keywords)
    {
        if (string.IsNullOrWhiteSpace(text) || keywords.Count == 0)
            return 0;

        var count = 0;
        foreach (var kw in keywords)
        {
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
                count++;
        }
        return count;
    }

    private static string RenderMarkdownSafe(string contentJson, CandidateProfile profile, string fallbackMarkdown)
    {
        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return fallbackMarkdown;

            var root = doc.RootElement;
            var exp = new List<ResumeDocumentExporter.ExportExperienceItem>();
            if (root.TryGetProperty("highlightedExperience", out var expProp) && expProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in expProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    exp.Add(new ResumeDocumentExporter.ExportExperienceItem(
                        ReadString(item, "company"),
                        ReadString(item, "title"),
                        ReadString(item, "period"),
                        ReadStringList(item, "bullets")));
                }
            }

            var model = new ResumeDocumentExporter.TailoredContentModel(
                ReadString(root, "headline"),
                ReadString(root, "tailoredSummary"),
                ReadStringList(root, "prioritizedSkills"),
                exp,
                ReadStringList(root, "highlightedProjects"));

            return ResumeDocumentExporter.RenderMarkdownFromStructured(model, profile);
        }
        catch (JsonException)
        {
            return fallbackMarkdown;
        }
    }

    private static string BuildSafeExportFileName(TailoredResume tailored, CandidateProfile profile, string ext)
    {
        var rawBase = !string.IsNullOrWhiteSpace(tailored.Title)
            ? tailored.Title
            : !string.IsNullOrWhiteSpace(profile.FullName)
                ? $"{profile.FullName}-resume"
                : "tailored-resume";

        var invalidChars = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(rawBase
            .Select(ch => invalidChars.Contains(ch) || char.IsWhiteSpace(ch) ? '-' : ch)
            .ToArray())
            .Trim('-');

        while (cleaned.Contains("--", StringComparison.Ordinal))
            cleaned = cleaned.Replace("--", "-", StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = "tailored-resume";

        if (cleaned.Length > 80)
            cleaned = cleaned[..80].Trim('-');

        return $"{cleaned.ToLowerInvariant()}.{ext}";
    }

    private static ResumeSummaryDto ToSummaryDto(ResumeDocument x) =>
        new(
            x.Id,
            x.FileName,
            x.ContentType,
            x.SizeBytes,
            x.UploadedAtUtc,
            x.VersionLabel,
            x.TargetRole,
            x.IsPrimary,
            x.ParseStatus,
            x.ParseSource,
            x.ParseWarning,
            x.FileSha256);

    private static ResumeDetailDto ToDetailDto(ResumeDocument resume, IReadOnlyList<CandidateSuggestion> suggestions)
    {
        JsonElement parsedProfile;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(resume.ParsedProfileJson) ? "{}" : resume.ParsedProfileJson);
            parsedProfile = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var empty = JsonDocument.Parse("{}");
            parsedProfile = empty.RootElement.Clone();
        }

        return new ResumeDetailDto(
            resume.Id,
            resume.FileName,
            resume.ContentType,
            resume.SizeBytes,
            resume.UploadedAtUtc,
            resume.VersionLabel,
            resume.TargetRole,
            resume.IsPrimary,
            resume.ParseStatus,
            resume.ParseSource,
            resume.ParseWarning,
            resume.FileSha256,
            resume.ExtractedText,
            parsedProfile,
            suggestions);
    }

    private static bool AreStringSetsEqual(IEnumerable<string> first, IEnumerable<string> second)
    {
        var left = new HashSet<string>(first.Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);
        var right = new HashSet<string>(second.Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);
        return left.SetEquals(right);
    }

    private static bool HasJsonArrayItems(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim() ?? ""
            : "";

    private static List<string> ReadStringList(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
            return [];

        return prop.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString()?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .ToList();
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to delete temporary or removed resume file at {Path}.", path);
        }
    }

    private sealed record VacancyGapReport(
        List<string> RequiredSkills,
        List<string> PreferredSkills,
        List<string> AllJobSkills,
        List<string> MatchedSkills,
        List<string> MissingRequiredSkills,
        List<string> MissingPreferredSkills);

    private sealed record TailoredExperiencePayload(
        string Company,
        string Title,
        string Period,
        List<string> Bullets);

    private sealed record TailoredContentPayload(
        string Headline,
        string TailoredSummary,
        List<string> PrioritizedSkills,
        List<TailoredExperiencePayload> HighlightedExperience,
        List<string> HighlightedProjects,
        List<string> ImprovementSuggestions,
        List<string> MissingRequirementsWarnings);
}
