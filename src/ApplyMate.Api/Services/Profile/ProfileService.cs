using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record ProfileSummarySuggestionResponse(
    Guid? SuggestionId,
    string HeadlineSuggestion,
    string ConciseSummary,
    string ExecutivePitch,
    IReadOnlyList<string> GroundedFactsUsed,
    IReadOnlyList<string> MissingProfileDetails);

/// <summary>
/// Manages the candidate's verified profile, completeness scoring, pending suggestions, and AI summary drafts.
/// </summary>
public sealed class ProfileService(AppDbContext db)
{
    public async Task<CandidateProfileResponse> GetProfileAsync(CancellationToken ct)
    {
        var profile = await db.CandidateProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        var pendingCount = await db.CandidateSuggestions
            .CountAsync(x => x.Status == "Pending", ct);

        return ToResponse(profile, pendingCount);
    }

    public async Task<CandidateProfileResponse> UpdateProfileAsync(CandidateProfileRequest request, CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Profile request payload is required.");

        if (!ValidationHelpers.IsValidOptionalEmail(request.Email))
            throw new ArgumentException("Please provide a valid email address.");

        if (!ValidationHelpers.IsSafeHttpUrl(request.LinkedInUrl))
            throw new ArgumentException("LinkedIn URL must be a valid http or https URL.");

        if (!ValidationHelpers.IsSafeHttpUrl(request.GitHubUrl))
            throw new ArgumentException("GitHub URL must be a valid http or https URL.");

        if (!ValidationHelpers.IsSafeHttpUrl(request.PortfolioUrl))
            throw new ArgumentException("Portfolio URL must be a valid http or https URL.");

        if (double.IsNaN(request.YearsExperience) ||
            double.IsInfinity(request.YearsExperience) ||
            request.YearsExperience < 0 ||
            request.YearsExperience > 80)
        {
            throw new ArgumentException("Years of experience must be between 0 and 80.");
        }

        if (request.EmploymentHistoryJson is not null && !ValidationHelpers.IsJsonArray(request.EmploymentHistoryJson))
            throw new ArgumentException("EmploymentHistoryJson must be a valid JSON array.");

        if (request.EducationJson is not null && !ValidationHelpers.IsJsonArray(request.EducationJson))
            throw new ArgumentException("EducationJson must be a valid JSON array.");

        if (request.SkillDetailsJson is not null && !ValidationHelpers.IsJsonArray(request.SkillDetailsJson))
            throw new ArgumentException("SkillDetailsJson must be a valid JSON array.");

        if (request.ProjectsJson is not null && !ValidationHelpers.IsJsonArray(request.ProjectsJson))
            throw new ArgumentException("ProjectsJson must be a valid JSON array.");

        if (request.AchievementsJson is not null && !ValidationHelpers.IsJsonArray(request.AchievementsJson))
            throw new ArgumentException("AchievementsJson must be a valid JSON array.");

        if (request.CertificationsJson is not null && !ValidationHelpers.IsJsonArray(request.CertificationsJson))
            throw new ArgumentException("CertificationsJson must be a valid JSON array.");

        var profile = await db.CandidateProfiles.FirstOrDefaultAsync(x => x.Id == 1, ct);
        var isNew = profile is null;
        profile ??= new CandidateProfile { Id = 1, WorkspaceId = db.CurrentWorkspaceId };

        profile.FullName = ValidationHelpers.SanitizeBounded(request.FullName, 200);
        profile.Email = ValidationHelpers.SanitizeBounded(request.Email, 254);
        profile.Phone = ValidationHelpers.SanitizeBounded(request.Phone, 50);
        profile.Headline = ValidationHelpers.SanitizeBounded(request.Headline, 300);
        profile.Summary = ValidationHelpers.SanitizeBounded(request.Summary, 4000);
        profile.YearsExperience = Math.Round(request.YearsExperience, 1);
        profile.Skills = ValidationHelpers.NormalizeStringList(request.Skills, maxItems: 150, maxItemLength: 100);
        profile.Locations = ValidationHelpers.NormalizeStringList(request.Locations, maxItems: 50, maxItemLength: 120);
        profile.RemotePreferred = request.RemotePreferred;
        profile.NoticePeriod = ValidationHelpers.SanitizeOptionalBounded(request.NoticePeriod, 100);
        profile.ExpectedSalary = ValidationHelpers.SanitizeOptionalBounded(request.ExpectedSalary, 120);
        profile.EmploymentHistoryJson = request.EmploymentHistoryJson ?? (string.IsNullOrWhiteSpace(profile.EmploymentHistoryJson) ? "[]" : profile.EmploymentHistoryJson);
        profile.EducationJson = request.EducationJson ?? (string.IsNullOrWhiteSpace(profile.EducationJson) ? "[]" : profile.EducationJson);

        if (request.PreferredWorkModes is not null)
            profile.PreferredWorkModes = ValidationHelpers.NormalizeStringList(request.PreferredWorkModes, maxItems: 20, maxItemLength: 60);
        if (request.PreferredJobTitles is not null)
            profile.PreferredJobTitles = ValidationHelpers.NormalizeStringList(request.PreferredJobTitles, maxItems: 50, maxItemLength: 120);
        if (request.EmploymentTypes is not null)
            profile.EmploymentTypes = ValidationHelpers.NormalizeStringList(request.EmploymentTypes, maxItems: 20, maxItemLength: 60);

        profile.CurrentCompensation = ValidationHelpers.SanitizeOptionalBounded(request.CurrentCompensation, 120);
        profile.WorkAuthorization = ValidationHelpers.SanitizeOptionalBounded(request.WorkAuthorization, 200);
        profile.LinkedInUrl = ValidationHelpers.SanitizeOptionalBounded(request.LinkedInUrl, 500);
        profile.GitHubUrl = ValidationHelpers.SanitizeOptionalBounded(request.GitHubUrl, 500);
        profile.PortfolioUrl = ValidationHelpers.SanitizeOptionalBounded(request.PortfolioUrl, 500);

        if (request.SkillDetailsJson is not null)
            profile.SkillDetailsJson = request.SkillDetailsJson;
        if (request.ProjectsJson is not null)
            profile.ProjectsJson = request.ProjectsJson;
        if (request.AchievementsJson is not null)
            profile.AchievementsJson = request.AchievementsJson;
        if (request.CertificationsJson is not null)
            profile.CertificationsJson = request.CertificationsJson;

        profile.UpdatedAtUtc = DateTime.UtcNow;

        if (isNew)
            db.CandidateProfiles.Add(profile);

        await db.SaveChangesAsync(ct);

        var pendingCount = await db.CandidateSuggestions.CountAsync(x => x.Status == "Pending", ct);
        return ToResponse(profile, pendingCount);
    }

    public async Task<IReadOnlyList<CandidateSuggestion>> GetSuggestionsAsync(CancellationToken ct)
    {
        return await db.CandidateSuggestions
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);
    }

    public async Task<CandidateSuggestion> ReviewSuggestionAsync(
        Guid id,
        ReviewSuggestionRequest request,
        CancellationToken ct)
    {
        if (request is null)
            throw new ArgumentException("Review request payload is required.");

        var suggestion = await db.CandidateSuggestions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (suggestion is null)
            throw new KeyNotFoundException($"Candidate suggestion '{id}' was not found.");

        if (!string.Equals(suggestion.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Candidate suggestion '{id}' has already been reviewed ({suggestion.Status}).");

        if (request.Approve)
        {
            var rawValueJson = string.IsNullOrWhiteSpace(request.OverrideValueJson)
                ? suggestion.SuggestedValueJson
                : request.OverrideValueJson.Trim();

            JsonDocument parsed;
            try
            {
                parsed = JsonDocument.Parse(rawValueJson);
            }
            catch (JsonException)
            {
                throw new ArgumentException("Approved value must be valid JSON.");
            }

            using (parsed)
            {
                var profile = await db.CandidateProfiles.FirstOrDefaultAsync(x => x.Id == 1, ct);
                var isNewProfile = profile is null;
                profile ??= new CandidateProfile { Id = 1, WorkspaceId = db.CurrentWorkspaceId };

                ApplySuggestionToProfile(profile, suggestion.FieldName, parsed.RootElement, rawValueJson);
                profile.UpdatedAtUtc = DateTime.UtcNow;

                if (isNewProfile)
                    db.CandidateProfiles.Add(profile);
            }

            suggestion.SuggestedValueJson = rawValueJson;
            suggestion.Status = "Approved";
        }
        else
        {
            suggestion.Status = "Rejected";
        }

        suggestion.ReviewedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return suggestion;
    }

    public async Task<ProfileSummarySuggestionResponse> GenerateProfileSummarySuggestionAsync(
        GenerateProfileSummaryRequest request,
        AiAssistantService ai,
        CancellationToken ct)
    {
        var profile = await db.CandidateProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        var primaryResume = await db.ResumeDocuments
            .AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(ct);

        var factContext = AiAssistantService.BuildCandidateFactContext(profile, primaryResume);
        var targetRole = ValidationHelpers.SanitizeOptionalBounded(request.TargetRole, 200);
        var tone = ValidationHelpers.SanitizeOptionalBounded(request.Tone, 80);

        var prompt = $"""
            Draft a grounded professional headline and candidate summary strictly from the verified candidate facts below.
            Target role focus: {targetRole ?? "General / matching candidate experience"}
            Preferred tone: {tone ?? "Clear, concise, factual"}

            Candidate Facts (JSON):
            {factContext}
            """;

        const string systemInstruction =
            "You help candidates draft accurate professional headlines and summaries. " +
            "Cite ONLY facts present in the supplied candidate context. Never invent skills, employers, years, metrics, or titles.";

        using var doc = await ai.InvokeStructuredWorkflowAsync(
            "ProfileSummary",
            prompt,
            systemInstruction,
            AiPromptsAndSchemas.ProfileSummarySchema,
            "low",
            ct);

        var root = doc.RootElement;
        var headlineSuggestion = ValidationHelpers.SanitizeBounded(ReadJsonString(root, "headlineSuggestion"), 300);
        var conciseSummary = ValidationHelpers.SanitizeBounded(ReadJsonString(root, "conciseSummary"), 4000);
        var executivePitch = ValidationHelpers.SanitizeBounded(ReadJsonString(root, "executivePitch"), 4000);
        var groundedFactsUsed = ReadJsonStringList(root, "groundedFactsUsed");
        var missingDetails = ReadJsonStringList(root, "missingProfileDetails");

        var summaryToSuggest = !string.IsNullOrWhiteSpace(conciseSummary) ? conciseSummary : executivePitch;
        Guid? suggestionId = null;

        if (!string.IsNullOrWhiteSpace(summaryToSuggest))
        {
            var rationaleParts = new List<string> { "AI-generated professional summary suggestion" };
            if (!string.IsNullOrWhiteSpace(targetRole))
                rationaleParts.Add($"for target role '{targetRole}'");
            if (!string.IsNullOrWhiteSpace(tone))
                rationaleParts.Add($"in a {tone} tone");

            var suggestion = new CandidateSuggestion
            {
                ResumeDocumentId = primaryResume?.Id,
                FieldName = "summary",
                SuggestedValueJson = JsonSerializer.Serialize(summaryToSuggest),
                Rationale = ValidationHelpers.SanitizeBounded(string.Join(" ", rationaleParts) + ".", 1000),
                ConfidenceNote = ValidationHelpers.SanitizeBounded(
                    groundedFactsUsed.Count > 0
                        ? $"Grounded in {groundedFactsUsed.Count} verified candidate facts. Review before approving."
                        : "Review and verify before applying to your profile.",
                    500),
                Status = "Pending",
                CreatedAtUtc = DateTime.UtcNow
            };

            db.CandidateSuggestions.Add(suggestion);
            await db.SaveChangesAsync(ct);
            suggestionId = suggestion.Id;
        }

        return new ProfileSummarySuggestionResponse(
            suggestionId,
            headlineSuggestion,
            conciseSummary,
            executivePitch,
            groundedFactsUsed,
            missingDetails);
    }

    public static CandidateProfileResponse ToResponse(CandidateProfile profile, int pendingSuggestionsCount)
    {
        var completeness = ComputeCompleteness(profile);
        return new CandidateProfileResponse(
            profile.Id,
            profile.FullName,
            profile.Email,
            profile.Phone,
            profile.Headline,
            profile.Summary,
            profile.YearsExperience,
            profile.Skills,
            profile.Locations,
            profile.EmploymentHistoryJson,
            profile.EducationJson,
            profile.RemotePreferred,
            profile.NoticePeriod,
            profile.ExpectedSalary,
            profile.UpdatedAtUtc,
            profile.PreferredWorkModes,
            profile.PreferredJobTitles,
            profile.EmploymentTypes,
            profile.CurrentCompensation,
            profile.WorkAuthorization,
            profile.LinkedInUrl,
            profile.GitHubUrl,
            profile.PortfolioUrl,
            profile.SkillDetailsJson,
            profile.ProjectsJson,
            profile.AchievementsJson,
            profile.CertificationsJson,
            completeness,
            pendingSuggestionsCount);
    }

    public static ProfileCompletenessDto ComputeCompleteness(CandidateProfile profile)
    {
        var score = 0;
        var completed = new List<string>();
        var missing = new List<string>();
        var steps = new List<string>();

        // 1. ContactInfo (15 pts)
        var hasBasicContact = !string.IsNullOrWhiteSpace(profile.FullName) && !string.IsNullOrWhiteSpace(profile.Email);
        var hasPhoneOrLink = !string.IsNullOrWhiteSpace(profile.Phone) ||
                             !string.IsNullOrWhiteSpace(profile.LinkedInUrl) ||
                             !string.IsNullOrWhiteSpace(profile.GitHubUrl) ||
                             !string.IsNullOrWhiteSpace(profile.PortfolioUrl);
        if (hasBasicContact && hasPhoneOrLink)
        {
            score += 15;
            completed.Add("ContactInfo");
        }
        else if (hasBasicContact)
        {
            score += 10;
            completed.Add("ContactInfo");
            steps.Add("Add a phone number or professional link (LinkedIn, GitHub, or portfolio).");
        }
        else
        {
            missing.Add("ContactInfo");
            steps.Add("Add your full name, email address, and phone number.");
        }

        // 2. HeadlineAndSummary (15 pts)
        var hasHeadline = !string.IsNullOrWhiteSpace(profile.Headline);
        var hasSummary = !string.IsNullOrWhiteSpace(profile.Summary);
        if (hasHeadline && hasSummary)
        {
            score += 15;
            completed.Add("HeadlineAndSummary");
        }
        else
        {
            if (hasHeadline) score += 7;
            if (hasSummary) score += 8;
            missing.Add("HeadlineAndSummary");
            steps.Add("Add a clear professional headline and career summary.");
        }

        // 3. Experience (10 pts)
        if (profile.YearsExperience > 0)
        {
            score += 10;
            completed.Add("Experience");
        }
        else
        {
            missing.Add("Experience");
            steps.Add("Specify your total years of professional experience.");
        }

        // 4. Skills (15 pts)
        if (profile.Skills.Count >= 3)
        {
            score += 15;
            completed.Add("Skills");
        }
        else if (profile.Skills.Count > 0)
        {
            score += 8;
            missing.Add("Skills");
            steps.Add("Add at least 3 core technical or domain skills to improve job matching.");
        }
        else
        {
            missing.Add("Skills");
            steps.Add("Add your key technical and domain skills.");
        }

        // 5. EmploymentHistory (15 pts)
        if (CountJsonArrayItems(profile.EmploymentHistoryJson) > 0)
        {
            score += 15;
            completed.Add("EmploymentHistory");
        }
        else
        {
            missing.Add("EmploymentHistory");
            steps.Add("Add your employment history entries with roles and accomplishments.");
        }

        // 6. Education (10 pts)
        if (CountJsonArrayItems(profile.EducationJson) > 0)
        {
            score += 10;
            completed.Add("Education");
        }
        else
        {
            missing.Add("Education");
            steps.Add("Add your education history.");
        }

        // 7. PreferencesAndWorkAuth (10 pts)
        var hasTargeting = profile.Locations.Count > 0 || profile.PreferredJobTitles.Count > 0;
        var hasWorkAuth = !string.IsNullOrWhiteSpace(profile.WorkAuthorization) || !string.IsNullOrWhiteSpace(profile.NoticePeriod);
        if (hasTargeting && hasWorkAuth)
        {
            score += 10;
            completed.Add("PreferencesAndWorkAuth");
        }
        else
        {
            if (hasTargeting) score += 5;
            if (hasWorkAuth) score += 5;
            missing.Add("PreferencesAndWorkAuth");
            steps.Add("Set your preferred job titles, locations, notice period, and work authorization.");
        }

        // 8. ProjectsAndCertifications (10 pts)
        var hasProjects = CountJsonArrayItems(profile.ProjectsJson) > 0;
        var hasCertsOrAchievements = CountJsonArrayItems(profile.CertificationsJson) > 0 ||
                                     CountJsonArrayItems(profile.AchievementsJson) > 0;
        if (hasProjects && hasCertsOrAchievements)
        {
            score += 10;
            completed.Add("ProjectsAndCertifications");
        }
        else if (hasProjects || hasCertsOrAchievements)
        {
            score += 6;
            completed.Add("ProjectsAndCertifications");
        }
        else
        {
            missing.Add("ProjectsAndCertifications");
            steps.Add("Add notable projects, achievements, or certifications to strengthen tailored resumes.");
        }

        return new ProfileCompletenessDto(
            Math.Clamp(score, 0, 100),
            completed,
            missing,
            steps);
    }

    private static void ApplySuggestionToProfile(
        CandidateProfile profile,
        string fieldName,
        JsonElement value,
        string rawValueJson)
    {
        var key = (fieldName ?? "").Trim();
        if (key.Equals("fullName", StringComparison.OrdinalIgnoreCase))
        {
            profile.FullName = ValidationHelpers.SanitizeBounded(ReadScalarAsString(value, "fullName"), 200);
        }
        else if (key.Equals("email", StringComparison.OrdinalIgnoreCase))
        {
            var email = ValidationHelpers.SanitizeBounded(ReadScalarAsString(value, "email"), 254);
            if (!ValidationHelpers.IsValidOptionalEmail(email))
                throw new ArgumentException("Suggested email address is invalid.");
            profile.Email = email;
        }
        else if (key.Equals("phone", StringComparison.OrdinalIgnoreCase))
        {
            profile.Phone = ValidationHelpers.SanitizeBounded(ReadScalarAsString(value, "phone"), 50);
        }
        else if (key.Equals("headline", StringComparison.OrdinalIgnoreCase))
        {
            profile.Headline = ValidationHelpers.SanitizeBounded(ReadScalarAsString(value, "headline"), 300);
        }
        else if (key.Equals("summary", StringComparison.OrdinalIgnoreCase))
        {
            profile.Summary = ValidationHelpers.SanitizeBounded(ReadScalarAsString(value, "summary"), 4000);
        }
        else if (key.Equals("yearsExperience", StringComparison.OrdinalIgnoreCase))
        {
            double years;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d))
                years = d;
            else if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), out var parsed))
                years = parsed;
            else
                throw new ArgumentException("Suggested yearsExperience must be a valid number.");

            if (double.IsNaN(years) || double.IsInfinity(years) || years < 0 || years > 80)
                throw new ArgumentException("Years of experience must be between 0 and 80.");
            profile.YearsExperience = Math.Round(years, 1);
        }
        else if (key.Equals("skills", StringComparison.OrdinalIgnoreCase))
        {
            profile.Skills = ValidationHelpers.NormalizeStringList(ReadStringArray(value, "skills"), 150, 100);
        }
        else if (key.Equals("locations", StringComparison.OrdinalIgnoreCase))
        {
            profile.Locations = ValidationHelpers.NormalizeStringList(ReadStringArray(value, "locations"), 50, 120);
        }
        else if (key.Equals("preferredJobTitles", StringComparison.OrdinalIgnoreCase))
        {
            profile.PreferredJobTitles = ValidationHelpers.NormalizeStringList(ReadStringArray(value, "preferredJobTitles"), 50, 120);
        }
        else if (key.Equals("preferredWorkModes", StringComparison.OrdinalIgnoreCase))
        {
            profile.PreferredWorkModes = ValidationHelpers.NormalizeStringList(ReadStringArray(value, "preferredWorkModes"), 20, 60);
        }
        else if (key.Equals("employmentTypes", StringComparison.OrdinalIgnoreCase))
        {
            profile.EmploymentTypes = ValidationHelpers.NormalizeStringList(ReadStringArray(value, "employmentTypes"), 20, 60);
        }
        else if (key.Equals("employmentHistory", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("employmentHistoryJson", StringComparison.OrdinalIgnoreCase))
        {
            EnsureJsonArray(value, rawValueJson, "employmentHistory");
            profile.EmploymentHistoryJson = rawValueJson;
        }
        else if (key.Equals("education", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("educationJson", StringComparison.OrdinalIgnoreCase))
        {
            EnsureJsonArray(value, rawValueJson, "education");
            profile.EducationJson = rawValueJson;
        }
        else if (key.Equals("projects", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("projectsJson", StringComparison.OrdinalIgnoreCase))
        {
            EnsureJsonArray(value, rawValueJson, "projects");
            profile.ProjectsJson = rawValueJson;
        }
        else if (key.Equals("achievements", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("achievementsJson", StringComparison.OrdinalIgnoreCase))
        {
            EnsureJsonArray(value, rawValueJson, "achievements");
            profile.AchievementsJson = rawValueJson;
        }
        else if (key.Equals("certifications", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("certificationsJson", StringComparison.OrdinalIgnoreCase))
        {
            EnsureJsonArray(value, rawValueJson, "certifications");
            profile.CertificationsJson = rawValueJson;
        }
        else if (key.Equals("skillDetails", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("skillDetailsJson", StringComparison.OrdinalIgnoreCase))
        {
            EnsureJsonArray(value, rawValueJson, "skillDetails");
            profile.SkillDetailsJson = rawValueJson;
        }
        else if (key.Equals("workAuthorization", StringComparison.OrdinalIgnoreCase))
        {
            profile.WorkAuthorization = ValidationHelpers.SanitizeOptionalBounded(ReadScalarAsString(value, "workAuthorization"), 200);
        }
        else if (key.Equals("noticePeriod", StringComparison.OrdinalIgnoreCase))
        {
            profile.NoticePeriod = ValidationHelpers.SanitizeOptionalBounded(ReadScalarAsString(value, "noticePeriod"), 100);
        }
        else if (key.Equals("linkedInUrl", StringComparison.OrdinalIgnoreCase))
        {
            var url = ValidationHelpers.SanitizeOptionalBounded(ReadScalarAsString(value, "linkedInUrl"), 500);
            if (!ValidationHelpers.IsSafeHttpUrl(url))
                throw new ArgumentException("LinkedIn URL must be a valid http or https URL.");
            profile.LinkedInUrl = url;
        }
        else if (key.Equals("gitHubUrl", StringComparison.OrdinalIgnoreCase))
        {
            var url = ValidationHelpers.SanitizeOptionalBounded(ReadScalarAsString(value, "gitHubUrl"), 500);
            if (!ValidationHelpers.IsSafeHttpUrl(url))
                throw new ArgumentException("GitHub URL must be a valid http or https URL.");
            profile.GitHubUrl = url;
        }
        else if (key.Equals("portfolioUrl", StringComparison.OrdinalIgnoreCase))
        {
            var url = ValidationHelpers.SanitizeOptionalBounded(ReadScalarAsString(value, "portfolioUrl"), 500);
            if (!ValidationHelpers.IsSafeHttpUrl(url))
                throw new ArgumentException("Portfolio URL must be a valid http or https URL.");
            profile.PortfolioUrl = url;
        }
        else
        {
            throw new ArgumentException($"Unsupported suggestion field '{fieldName}'.");
        }
    }

    private static string ReadScalarAsString(JsonElement el, string field) =>
        el.ValueKind switch
        {
            JsonValueKind.String => el.GetString() ?? "",
            JsonValueKind.Null => "",
            _ => throw new ArgumentException($"Value for '{field}' must be a JSON string.")
        };

    private static IEnumerable<string> ReadStringArray(JsonElement el, string field)
    {
        if (el.ValueKind != JsonValueKind.Array)
            throw new ArgumentException($"Value for '{field}' must be a JSON array of strings.");

        var list = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var val = item.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                    list.Add(val);
            }
        }
        return list;
    }

    private static void EnsureJsonArray(JsonElement el, string rawJson, string field)
    {
        if (el.ValueKind != JsonValueKind.Array || rawJson.Length > 250_000)
            throw new ArgumentException($"Value for '{field}' must be a valid JSON array under 250 KB.");
    }

    private static int CountJsonArrayItems(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static string ReadJsonString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? ""
            : "";

    private static List<string> ReadJsonStringList(JsonElement root, string name)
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
}
