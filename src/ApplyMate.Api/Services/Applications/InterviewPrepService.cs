using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record InterviewPrepGenerationResult(
    List<InterviewPrepItem> Items,
    string Source);

public sealed record InterviewEvaluationResult(
    InterviewPrepItem Item,
    int ScoreOutOfTen,
    List<string> Strengths,
    List<string> GapsOrRisks,
    string ImprovedStarOutline,
    string LikelyFollowUpQuestion);

public sealed class InterviewPrepService(AppDbContext db)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly string[] DefaultCategories =
    [
        "Technical",
        "Behavioral",
        "SystemDesign",
        "ResumeDeepDive",
        "VacancySpecific"
    ];

    private static readonly string[] AllowedCategories =
    [
        "Technical",
        "Behavioral",
        "SystemDesign",
        "ResumeDeepDive",
        "VacancySpecific",
        "Coding"
    ];

    public async Task<List<InterviewPrepItem>> ListAsync(
        Guid? applicationId,
        Guid? jobPostingId,
        string? category,
        CancellationToken ct)
    {
        var query = db.InterviewPrepItems.AsNoTracking().AsQueryable();

        if (applicationId is not null)
            query = query.Where(x => x.JobApplicationId == applicationId.Value);

        if (jobPostingId is not null)
            query = query.Where(x => x.JobPostingId == jobPostingId.Value);

        if (!string.IsNullOrWhiteSpace(category) && !category.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var normalized = NormalizeCategory(category)
                ?? throw new ArgumentException($"Unsupported interview prep category '{category}'.");
            query = query.Where(x => x.Category == normalized);
        }

        return await query
            .OrderByDescending(x => x.IsSaved)
            .ThenByDescending(x => x.UpdatedAtUtc)
            .ToListAsync(ct);
    }

    public async Task<InterviewPrepGenerationResult> GenerateAsync(
        GenerateInterviewPrepRequest req,
        AiAssistantService ai,
        GeminiApiClient gemini,
        CancellationToken ct)
    {
        if (req.JobApplicationId is null && req.JobPostingId is null)
            throw new ArgumentException("Either JobApplicationId or JobPostingId is required.");

        var countPerCategory = Math.Clamp(req.CountPerCategory, 1, 5);

        JobApplication? application = null;
        JobPosting? job = null;
        if (req.JobApplicationId is not null)
        {
            application = await db.JobApplications
                .AsNoTracking()
                .Include(x => x.JobPosting)
                .FirstOrDefaultAsync(x => x.Id == req.JobApplicationId.Value, ct)
                ?? throw new KeyNotFoundException("Application not found.");

            if (req.JobPostingId is not null && req.JobPostingId.Value != application.JobPostingId)
                throw new ArgumentException("JobPostingId does not match the specified application.");

            job = application.JobPosting
                ?? throw new KeyNotFoundException("Associated job posting was not found.");
        }
        else if (req.JobPostingId is not null)
        {
            job = await db.JobPostings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == req.JobPostingId.Value, ct)
                ?? throw new KeyNotFoundException("Job posting not found.");
        }

        var categories = ResolveCategories(req.Categories);
        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        ResumeDocument? resume = null;
        if (application?.ResumeDocumentId is not null)
        {
            resume = await db.ResumeDocuments.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == application.ResumeDocumentId.Value, ct);
        }
        resume ??= await db.ResumeDocuments.AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(ct);

        List<InterviewPrepItem> items;
        string source;

        if (gemini.IsConfigured)
        {
            items = await GenerateWithGeminiAsync(
                job!,
                application?.Id,
                profile,
                resume,
                categories,
                countPerCategory,
                ai,
                ct);
            source = "Gemini";
        }
        else
        {
            items = GenerateDeterministicTemplates(
                job!,
                application?.Id,
                profile,
                categories,
                countPerCategory);
            source = "DeterministicTemplate";
        }

        db.InterviewPrepItems.AddRange(items);
        await db.SaveChangesAsync(ct);

        return new InterviewPrepGenerationResult(items, source);
    }

    public async Task<InterviewPrepItem> CreateAsync(CreateInterviewPrepItemRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Question))
            throw new ArgumentException("Question is required.");

        var category = string.IsNullOrWhiteSpace(req.Category)
            ? "Technical"
            : NormalizeCategory(req.Category) ?? ValidationHelpers.SanitizeBounded(req.Category, 50);

        Guid? jobPostingId = req.JobPostingId;
        if (req.JobApplicationId is not null)
        {
            var app = await db.JobApplications.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == req.JobApplicationId.Value, ct)
                ?? throw new KeyNotFoundException("Application not found.");

            if (jobPostingId is not null && jobPostingId.Value != app.JobPostingId)
                throw new ArgumentException("JobPostingId does not match the specified application.");

            jobPostingId ??= app.JobPostingId;
        }
        else if (jobPostingId is not null)
        {
            if (!await db.JobPostings.AnyAsync(x => x.Id == jobPostingId.Value, ct))
                throw new KeyNotFoundException("Job posting not found.");
        }

        var now = DateTime.UtcNow;
        var item = new InterviewPrepItem
        {
            JobApplicationId = req.JobApplicationId,
            JobPostingId = jobPostingId,
            Category = category,
            Question = ValidationHelpers.SanitizeBounded(req.Question, 2000),
            StarOutlineJson = JsonSerializer.Serialize(new
            {
                rationale = "User-created interview preparation prompt.",
                starSituationHint = "",
                starTaskHint = "",
                starActionHint = "",
                starResultHint = "",
                groundedCandidateFacts = Array.Empty<string>(),
                gapsToVerify = Array.Empty<string>()
            }, WebJsonOptions),
            CandidateDraftAnswer = ValidationHelpers.SanitizeBounded(req.CandidateDraftAnswer, 20_000),
            Notes = ValidationHelpers.SanitizeBounded(req.Notes, 10_000),
            IsSaved = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.InterviewPrepItems.Add(item);
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task<InterviewPrepItem> UpdateAsync(Guid id, UpdateInterviewPrepItemRequest req, CancellationToken ct)
    {
        var item = await db.InterviewPrepItems.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Interview prep item not found.");

        if (req.CandidateDraftAnswer is not null)
            item.CandidateDraftAnswer = ValidationHelpers.SanitizeBounded(req.CandidateDraftAnswer, 20_000);

        if (req.Notes is not null)
            item.Notes = ValidationHelpers.SanitizeBounded(req.Notes, 10_000);

        if (req.IsSaved is not null)
            item.IsSaved = req.IsSaved.Value;

        item.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await db.InterviewPrepItems.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Interview prep item not found.");

        db.InterviewPrepItems.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    public Task<InterviewEvaluationResult> EvaluateAnswerAsync(
        Guid id,
        EvaluateInterviewAnswerRequest req,
        AiAssistantService ai,
        CancellationToken ct) =>
        EvaluateAnswerCoreAsync(id, req, ai, gemini: null, ct);

    public Task<InterviewEvaluationResult> EvaluateAnswerAsync(
        Guid id,
        EvaluateInterviewAnswerRequest req,
        AiAssistantService ai,
        GeminiApiClient gemini,
        CancellationToken ct)
    {
        if (!gemini.IsConfigured)
        {
            throw new GeminiApiException(
                GeminiErrorCategory.NotConfigured,
                "Gemini API key is not configured. Set GEMINI_API_KEY on the server to evaluate interview answers.");
        }

        return EvaluateAnswerCoreAsync(id, req, ai, gemini, ct);
    }

    private async Task<InterviewEvaluationResult> EvaluateAnswerCoreAsync(
        Guid id,
        EvaluateInterviewAnswerRequest req,
        AiAssistantService ai,
        GeminiApiClient? gemini,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Answer))
            throw new ArgumentException("Answer must not be empty.");

        if (gemini is { IsConfigured: false })
        {
            throw new GeminiApiException(
                GeminiErrorCategory.NotConfigured,
                "Gemini API key is not configured. Set GEMINI_API_KEY on the server to evaluate interview answers.");
        }

        var item = await db.InterviewPrepItems.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Interview prep item not found.");

        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        var primaryResume = await db.ResumeDocuments.AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(ct);

        JobPosting? job = null;
        if (item.JobPostingId is not null)
        {
            job = await db.JobPostings.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == item.JobPostingId.Value, ct);
        }

        var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, primaryResume);
        var vacancyContext = job is not null ? AiAssistantService.BuildVacancyFactContext(job) : "{}";
        var boundedAnswer = ValidationHelpers.SanitizeBounded(req.Answer, 20_000);

        var prompt =
            $"Evaluate the candidate's draft answer to the interview question below.\n\n" +
            $"CATEGORY: {item.Category}\n" +
            $"QUESTION: {item.Question}\n" +
            $"CANDIDATE ANSWER:\n{boundedAnswer}\n\n" +
            $"VERIFIED CANDIDATE FACTS:\n{candidateContext}\n\n" +
            $"TARGET VACANCY FACTS:\n{vacancyContext}\n\n" +
            "Score from 1 to 10 based on clarity, technical/role depth, STAR structure, and alignment with verified facts. " +
            "Do NOT invent any claims or metrics not stated by the candidate or verified facts; flag unsupported claims or missing details in gapsOrRisks.";

        var systemInstruction =
            "You are an objective technical and behavioral interview coach. Evaluate answers accurately and ground improvements strictly in verified candidate facts.";

        using var doc = await ai.InvokeStructuredWorkflowAsync(
            "InterviewAnswerEvaluation",
            prompt,
            systemInstruction,
            AiPromptsAndSchemas.InterviewEvaluationSchema,
            "medium",
            ct);

        var root = doc.RootElement;
        var score = root.TryGetProperty("scoreOutOfTen", out var scoreEl) && scoreEl.TryGetInt32(out var rawScore)
            ? Math.Clamp(rawScore, 0, 10)
            : 0;
        var strengths = ReadStringArray(root, "strengths");
        var gapsOrRisks = ReadStringArray(root, "gapsOrRisks");
        var improvedStarOutline = ReadString(root, "improvedStarOutline");
        var likelyFollowUp = ReadString(root, "likelyFollowUpQuestion");

        var feedbackText = FormatEvaluationFeedback(score, strengths, gapsOrRisks, improvedStarOutline, likelyFollowUp);

        item.CandidateDraftAnswer = boundedAnswer;
        item.EvaluationScore = score;
        item.EvaluationFeedback = feedbackText;
        item.UpdatedAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        return new InterviewEvaluationResult(
            item,
            score,
            strengths,
            gapsOrRisks,
            improvedStarOutline,
            likelyFollowUp);
    }

    private async Task<List<InterviewPrepItem>> GenerateWithGeminiAsync(
        JobPosting job,
        Guid? jobApplicationId,
        CandidateProfile profile,
        ResumeDocument? resume,
        IReadOnlyList<string> categories,
        int countPerCategory,
        AiAssistantService ai,
        CancellationToken ct)
    {
        var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, resume);
        var vacancyContext = AiAssistantService.BuildVacancyFactContext(job);

        var prompt =
            $"Generate {countPerCategory} interview preparation question(s) for EACH of these categories: {string.Join(", ", categories)}.\n\n" +
            $"VERIFIED CANDIDATE FACTS:\n{candidateContext}\n\n" +
            $"TARGET VACANCY FACTS:\n{vacancyContext}\n\n" +
            "For each question provide:\n" +
            "- category (one of the requested categories)\n" +
            "- question tailored to the vacancy and candidate background\n" +
            "- rationale explaining why an interviewer for this role asks it\n" +
            "- STAR hints (starSituationHint, starTaskHint, starActionHint, starResultHint) that guide the candidate WITHOUT inventing facts or metrics\n" +
            "- groundedCandidateFacts listing ONLY facts directly present in the candidate profile/resume\n" +
            "- gapsToVerify listing missing evidence or unverified requirements the candidate should verify/prepare.";

        var systemInstruction =
            "You are a senior interview coach preparing tailored, realistic interview questions grounded strictly in verified candidate and job facts.";

        using var doc = await ai.InvokeStructuredWorkflowAsync(
            "InterviewQuestionGeneration",
            prompt,
            systemInstruction,
            AiPromptsAndSchemas.InterviewQuestionsSchema,
            "medium",
            ct);

        if (!doc.RootElement.TryGetProperty("questions", out var questionsEl) ||
            questionsEl.ValueKind != JsonValueKind.Array ||
            questionsEl.GetArrayLength() == 0)
        {
            throw new GeminiApiException(
                GeminiErrorCategory.InvalidResponse,
                "Gemini did not return any structured interview questions.");
        }

        var now = DateTime.UtcNow;
        var results = new List<InterviewPrepItem>();

        foreach (var qEl in questionsEl.EnumerateArray())
        {
            var questionText = ReadString(qEl, "question");
            if (string.IsNullOrWhiteSpace(questionText)) continue;

            var rawCategory = ReadString(qEl, "category");
            var category = NormalizeCategory(rawCategory) ?? categories[0];

            var starOutline = JsonSerializer.Serialize(new
            {
                rationale = ReadString(qEl, "rationale"),
                starSituationHint = ReadString(qEl, "starSituationHint"),
                starTaskHint = ReadString(qEl, "starTaskHint"),
                starActionHint = ReadString(qEl, "starActionHint"),
                starResultHint = ReadString(qEl, "starResultHint"),
                groundedCandidateFacts = ReadStringArray(qEl, "groundedCandidateFacts"),
                gapsToVerify = ReadStringArray(qEl, "gapsToVerify")
            }, WebJsonOptions);

            results.Add(new InterviewPrepItem
            {
                JobPostingId = job.Id,
                JobApplicationId = jobApplicationId,
                Category = category,
                Question = ValidationHelpers.SanitizeBounded(questionText, 2000),
                StarOutlineJson = starOutline,
                IsSaved = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }

        if (results.Count == 0)
        {
            throw new GeminiApiException(
                GeminiErrorCategory.InvalidResponse,
                "Gemini returned interview questions without valid question text.");
        }

        return results;
    }

    private static List<InterviewPrepItem> GenerateDeterministicTemplates(
        JobPosting job,
        Guid? jobApplicationId,
        CandidateProfile profile,
        IReadOnlyList<string> categories,
        int countPerCategory)
    {
        var now = DateTime.UtcNow;
        var matchedSkills = profile.Skills
            .Intersect(job.Skills, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var missingSkills = job.Skills
            .Except(profile.Skills, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var allTargetSkills = job.Skills.Concat(job.PreferredSkills)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var verifiedRoles = ExtractEmploymentRoleLabels(profile.EmploymentHistoryJson);
        var verifiedProjects = ExtractProjectNames(profile.ProjectsJson);

        var groundedFacts = new List<string>();
        if (!string.IsNullOrWhiteSpace(profile.Headline))
            groundedFacts.Add($"Headline: {profile.Headline}");
        if (profile.YearsExperience > 0)
            groundedFacts.Add($"Declared years of experience: {profile.YearsExperience:0.#}");
        if (matchedSkills.Count > 0)
            groundedFacts.Add($"Verified matching skills: {string.Join(", ", matchedSkills)}");
        if (verifiedRoles.Count > 0)
            groundedFacts.Add($"Verified past roles: {string.Join("; ", verifiedRoles.Take(3))}");
        if (verifiedProjects.Count > 0)
            groundedFacts.Add($"Verified projects: {string.Join(", ", verifiedProjects.Take(3))}");

        var baseGaps = new List<string>
        {
            "Gemini API key is not configured on the server; generated deterministic template prompts from verified job and profile fields."
        };
        if (missingSkills.Count > 0)
            baseGaps.Add($"Vacancy skills missing from verified profile: {string.Join(", ", missingSkills)}");
        if (verifiedRoles.Count == 0)
            baseGaps.Add("EmploymentHistory is empty in profile; verify which past role you will anchor your examples in.");

        var items = new List<InterviewPrepItem>();

        foreach (var category in categories)
        {
            for (var index = 0; index < countPerCategory; index++)
            {
                var (question, rationale, situation, task, action, result) = BuildTemplateForCategory(
                    category,
                    index,
                    job,
                    profile,
                    matchedSkills,
                    missingSkills,
                    allTargetSkills,
                    verifiedRoles,
                    verifiedProjects);

                var outlineJson = JsonSerializer.Serialize(new
                {
                    rationale,
                    starSituationHint = situation,
                    starTaskHint = task,
                    starActionHint = action,
                    starResultHint = result,
                    groundedCandidateFacts = groundedFacts,
                    gapsToVerify = baseGaps
                }, WebJsonOptions);

                items.Add(new InterviewPrepItem
                {
                    JobPostingId = job.Id,
                    JobApplicationId = jobApplicationId,
                    Category = category,
                    Question = ValidationHelpers.SanitizeBounded(question, 2000),
                    StarOutlineJson = outlineJson,
                    IsSaved = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            }
        }

        return items;
    }

    private static (string Question, string Rationale, string Situation, string Task, string Action, string Result) BuildTemplateForCategory(
        string category,
        int index,
        JobPosting job,
        CandidateProfile profile,
        List<string> matchedSkills,
        List<string> missingSkills,
        List<string> allTargetSkills,
        List<string> verifiedRoles,
        List<string> verifiedProjects)
    {
        var primarySkill = matchedSkills.Count > 0
            ? matchedSkills[index % matchedSkills.Count]
            : allTargetSkills.Count > 0
                ? allTargetSkills[index % allTargetSkills.Count]
                : "your core stack";

        var secondarySkill = missingSkills.Count > 0
            ? missingSkills[index % missingSkills.Count]
            : allTargetSkills.Count > 1
                ? allTargetSkills[(index + 1) % allTargetSkills.Count]
                : primarySkill;

        var roleAnchor = verifiedRoles.Count > 0
            ? verifiedRoles[index % verifiedRoles.Count]
            : "a verified role from your background";

        var projectAnchor = verifiedProjects.Count > 0
            ? verifiedProjects[index % verifiedProjects.Count]
            : "a verified project from your profile";

        return category switch
        {
            "Technical" => index == 0
                ? (
                    $"Walk through a production feature or service you built with {primarySkill} that relates directly to {job.Title} at {job.Company}. What technical trade-offs did you make?",
                    $"Assesses practical depth in {primarySkill}, which is directly referenced in the vacancy requirements.",
                    $"Describe the system context in {roleAnchor} where {primarySkill} was required.",
                    "Clarify the reliability, latency, or maintainability constraints you owned.",
                    $"Detail how you implemented, tested, and debugged the {primarySkill} solution.",
                    "Share only verified outcomes you can substantiate (e.g., error reduction, test coverage, delivery speed)."
                )
                : (
                    $"The {job.Title} posting lists {secondarySkill}. How do your verified skills ({(profile.Skills.Count > 0 ? string.Join(", ", profile.Skills.Take(5)) : "from your profile")}) transfer to working effectively with {secondarySkill}?",
                    $"Probes readiness to bridge vacancy requirements in {secondarySkill} using verified experience.",
                    "Reference a verified project where you ramped up on an unfamiliar tool or domain.",
                    $"Explain how you established technical correctness around {secondarySkill}-adjacent concepts.",
                    "Walk through your debugging, documentation review, and validation steps.",
                    "State honest boundaries of your current familiarity and verified ramp-up speed."
                ),

            "Behavioral" => index == 0
                ? (
                    $"Tell me about a time in {roleAnchor} when requirements changed mid-delivery or a technical disagreement arose. How did you align stakeholders and ship?",
                    $"Evaluates ownership, communication, and adaptability expected for {job.Title}.",
                    $"Set the scene within {roleAnchor} without embellishing scope or team size.",
                    "Explain what alignment or delivery outcome you were responsible for.",
                    "Describe concrete steps you took to resolve the disagreement or reprioritize work.",
                    "Summarize the verified outcome and what you would repeat or improve."
                )
                : (
                    $"Describe a challenging bug, outage, or missed assumption you encountered in {projectAnchor}. How did you diagnose root cause and prevent recurrence?",
                    "Assesses accountability, debugging rigor, and blameless post-incident habits.",
                    $"Identify the verified system or project context ({projectAnchor}).",
                    "Describe the impact or risk you needed to contain.",
                    "Detail the exact diagnostic evidence you gathered and fix you implemented.",
                    "Share verified follow-up safeguards (tests, monitoring, documentation) you added."
                ),

            "SystemDesign" => index == 0
                ? (
                    $"Design a core service or workflow relevant to {job.Title} at {job.Company} using {(allTargetSkills.Count > 0 ? string.Join(", ", allTargetSkills.Take(4)) : "the job's target stack")}. How would you handle scale, failures, and observability?",
                    $"Tests architectural reasoning aligned with {job.Company}'s {job.Title} scope ({job.ExperienceLevel}).",
                    "Clarify functional requirements, data consistency needs, and expected traffic assumptions explicitly.",
                    "Break down API boundaries, storage schema, and failure modes.",
                    "Explain trade-offs (caching, async queues, idempotency, retries, schema evolution).",
                    "Identify bottlenecks and how you would measure SLOs in production."
                )
                : (
                    $"If you had to evolve an existing monolith or legacy workflow into a maintainable architecture for {job.Title} ({job.WorkMode}), how would you sequence migrations safely?",
                    "Evaluates incremental architecture migration and risk management.",
                    "Anchor your approach on realistic operational constraints.",
                    "Define zero-downtime migration milestones and rollback criteria.",
                    "Outline contract versioning, dual-writes or strangler patterns, and verification checks.",
                    "Explain how you validate parity before decommissioning legacy paths."
                ),

            "ResumeDeepDive" => index == 0
                ? (
                    $"Looking at {roleAnchor}, what was the hardest technical problem you personally owned, and which parts were handled by teammates?",
                    "Separates individual verified contributions from broader team outcomes.",
                    $"Reference {roleAnchor} accurately as recorded in your profile.",
                    "State your specific individual responsibility clearly.",
                    "Walk through the implementation decisions you personally drove.",
                    "Share concrete, verifiable results without rounding up or inflating metrics."
                )
                : (
                    $"Deep-dive into {projectAnchor}: why did you choose that architecture and tech stack, and what would you change today?",
                    "Tests depth of ownership on verified resume projects.",
                    $"Summarize the original goal of {projectAnchor}.",
                    "Explain the technical constraints you faced.",
                    "Walk through key modules, data flows, and testing strategy.",
                    "Discuss real limitations discovered after shipping and verified improvements."
                ),

            "VacancySpecific" => index == 0
                ? (
                    $"Why are you targeting the {job.Title} role at {job.Company} ({job.Location}, {job.WorkMode}), and how does your verified background fit their needs?",
                    "Checks genuine role alignment and clarity on company/role expectations.",
                    $"Connect your verified headline ({(string.IsNullOrWhiteSpace(profile.Headline) ? "from your profile" : profile.Headline)}) to the role.",
                    $"Address the core skills sought ({(allTargetSkills.Count > 0 ? string.Join(", ", allTargetSkills.Take(5)) : "listed in description")}).",
                    "Map 2–3 verified past experiences directly to responsibilities in the job description.",
                    "State clearly what you bring on day one and what you want to learn."
                )
                : (
                    $"In the {job.Title} role at {job.Company}, what would you prioritize in your first 30–60 days to deliver value safely?",
                    "Evaluates structured onboarding, domain learning, and pragmatic execution.",
                    "Acknowledge the codebase, team processes, and domain context you would need to learn first.",
                    "Define realistic 30-day learning and 60-day delivery milestones.",
                    "Describe how you gather context via code reviews, observability, and stakeholder syncs.",
                    "Highlight how you validate early deliverables with automated tests and feedback."
                ),

            _ => ( // "Coding"
                $"Implement and explain a clean, production-ready solution in {primarySkill} for a domain task relevant to {job.Title} (handling edge cases, validation, and complexity).",
                $"Assesses coding fluency, edge-case discipline, and complexity analysis in {primarySkill}.",
                "Restate problem constraints, input bounds, and failure conditions before coding.",
                "Select appropriate data structures and error handling semantics.",
                "Write modular, readable code and trace edge cases step-by-step.",
                "State time/space complexity and outline unit tests to verify correctness."
            )
        };
    }

    private static List<string> ResolveCategories(List<string>? requested)
    {
        if (requested is null || requested.Count == 0)
            return [.. DefaultCategories];

        var normalized = new List<string>();
        foreach (var raw in requested)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var cat = NormalizeCategory(raw)
                ?? throw new ArgumentException(
                    $"Unsupported interview prep category '{raw}'. Allowed: {string.Join(", ", AllowedCategories)}.");
            if (!normalized.Contains(cat, StringComparer.OrdinalIgnoreCase))
                normalized.Add(cat);
        }

        return normalized.Count > 0 ? normalized : [.. DefaultCategories];
    }

    internal static string? NormalizeCategory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var compact = raw.Trim()
            .Replace(" ", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal);

        return AllowedCategories.FirstOrDefault(c => c.Equals(compact, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> ExtractEmploymentRoleLabels(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var roles = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var title = ReadString(item, "title");
                var company = ReadString(item, "company");
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(company))
                    roles.Add($"{title} at {company}");
                else if (!string.IsNullOrWhiteSpace(title))
                    roles.Add(title);
                else if (!string.IsNullOrWhiteSpace(company))
                    roles.Add(company);
            }
            return roles;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> ExtractProjectNames(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var names = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var name = ReadString(item, "name");
                if (!string.IsNullOrWhiteSpace(name))
                    names.Add(name);
            }
            return names;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string FormatEvaluationFeedback(
        int score,
        List<string> strengths,
        List<string> gapsOrRisks,
        string improvedStarOutline,
        string likelyFollowUp)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Score: {score}/10");

        if (strengths.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Strengths:");
            foreach (var s in strengths) sb.AppendLine($"- {s}");
        }

        if (gapsOrRisks.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Gaps or Risks:");
            foreach (var g in gapsOrRisks) sb.AppendLine($"- {g}");
        }

        if (!string.IsNullOrWhiteSpace(improvedStarOutline))
        {
            sb.AppendLine();
            sb.AppendLine("Improved STAR Outline:");
            sb.AppendLine(improvedStarOutline);
        }

        if (!string.IsNullOrWhiteSpace(likelyFollowUp))
        {
            sb.AppendLine();
            sb.AppendLine($"Likely Follow-Up Question: {likelyFollowUp}");
        }

        return sb.ToString().Trim();
    }

    private static string ReadString(JsonElement obj, string propName)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(propName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString()?.Trim() ?? "";
        }
        return "";
    }

    private static List<string> ReadStringArray(JsonElement obj, string propName)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(propName, out var prop) ||
            prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return prop.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString()?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Cast<string>()
            .ToList();
    }
}
