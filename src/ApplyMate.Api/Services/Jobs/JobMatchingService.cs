using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record JobAiMatchInsight(
    Guid JobPostingId,
    DateTime AnalyzedAtUtc,
    JsonElement VacancyAnalysis,
    JsonElement CandidateMatch,
    JobMatchResult DeterministicMatch,
    string Disclaimer);

public sealed partial class JobMatchingService(
    AppDbContext db,
    ILogger<JobMatchingService>? logger = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly MatchingPreferencesDto DefaultPreferences = new(
        RequiredSkillWeight: 45,
        PreferredSkillWeight: 15,
        ExperienceWeight: 15,
        TitleWeight: 10,
        LocationWeight: 5,
        RemoteWeight: 5,
        EmploymentTypeWeight: 5,
        MinimumScoreFilter: 0);

    private static readonly HashSet<string> TitleStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or", "the", "a", "an", "for", "of", "in", "at", "to", "with", "on", "by", "as"
    };

    private static readonly Dictionary<string, string[]> LocationAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["us"] = ["us", "usa", "united states", "u.s.", "north america"],
        ["usa"] = ["us", "usa", "united states", "u.s.", "north america"],
        ["united states"] = ["us", "usa", "united states", "u.s.", "north america"],
        ["uk"] = ["uk", "united kingdom", "u.k.", "london", "britain", "england"],
        ["united kingdom"] = ["uk", "united kingdom", "u.k.", "london", "britain", "england"],
        ["nyc"] = ["nyc", "new york", "new york city"],
        ["new york"] = ["nyc", "new york", "new york city"],
        ["sf"] = ["sf", "san francisco", "bay area"],
        ["san francisco"] = ["sf", "san francisco", "bay area"],
        ["bengaluru"] = ["bengaluru", "bangalore", "india"],
        ["bangalore"] = ["bengaluru", "bangalore", "india"],
        ["eu"] = ["eu", "europe", "emea"],
        ["europe"] = ["eu", "europe", "emea"]
    };

    public async Task<List<JobMatchResult>> GetMatchesAsync(
        bool includeDismissed = false,
        bool includeStale = false,
        int? minScore = null,
        CancellationToken ct = default)
    {
        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        var weights = await LoadMatchingPreferencesAsync(ct);
        var effectiveMinScore = Math.Clamp(minScore ?? weights.MinimumScoreFilter, 0, 100);

        var query = db.JobPostings.AsNoTracking().AsQueryable();
        if (!includeDismissed)
            query = query.Where(x => !x.IsDismissed);
        if (!includeStale)
            query = query.Where(x => !x.IsStale);

        var jobs = await query.ToListAsync(ct);

        var results = jobs
            .Select(job => EvaluateJobMatch(profile, job, weights))
            .Where(m => m.Score >= effectiveMinScore)
            .OrderByDescending(m => m.Score)
            .ThenByDescending(m => m.MatchedSkills.Count)
            .ThenByDescending(m => m.Job.LastSeenAtUtc)
            .ToList();

        return results;
    }

    public JobMatchResult EvaluateJobMatch(
        CandidateProfile profile,
        JobPosting job,
        MatchingPreferencesDto? customWeights = null)
    {
        var weights = SanitizeWeights(customWeights ?? DefaultPreferences);

        var candidateSkills = BuildNormalizedSkillSet(profile);
        var requiredSkills = NormalizeDistinctList(job.Skills);
        var preferredSkills = NormalizeDistinctList(job.PreferredSkills)
            .Where(s => !requiredSkills.Contains(s, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var verificationNeeded = new List<string>();
        var concerns = new List<string>();
        var recommendationReasons = new List<string>();

        // 1. Required Skills
        var matchedRequired = requiredSkills.Where(s => candidateSkills.Contains(s)).ToList();
        var missingRequired = requiredSkills.Where(s => !candidateSkills.Contains(s)).ToList();

        int requiredScore;
        if (requiredSkills.Count == 0)
        {
            requiredScore = (int)Math.Round(weights.RequiredSkillWeight * 0.40);
            verificationNeeded.Add("No structured required skills were detected in this vacancy; inspect the description carefully.");
        }
        else
        {
            requiredScore = (int)Math.Round(weights.RequiredSkillWeight * ((double)matchedRequired.Count / requiredSkills.Count));
            if (matchedRequired.Count > 0)
            {
                var sample = string.Join(", ", matchedRequired.Take(5));
                var extra = matchedRequired.Count > 5 ? $" (+{matchedRequired.Count - 5} more)" : "";
                recommendationReasons.Add($"Matches {matchedRequired.Count} of {requiredSkills.Count} detected required skills: {sample}{extra}.");
            }
            if (missingRequired.Count > 0)
            {
                var sample = string.Join(", ", missingRequired.Take(5));
                var extra = missingRequired.Count > 5 ? $" (+{missingRequired.Count - 5} more)" : "";
                concerns.Add($"Required skills not currently listed on your profile: {sample}{extra}.");
            }
        }

        // 2. Preferred Skills
        var matchedPreferred = preferredSkills.Where(s => candidateSkills.Contains(s)).ToList();
        int preferredScore;
        if (preferredSkills.Count == 0)
        {
            preferredScore = (int)Math.Round(weights.PreferredSkillWeight * 0.50);
        }
        else
        {
            preferredScore = (int)Math.Round(weights.PreferredSkillWeight * ((double)matchedPreferred.Count / preferredSkills.Count));
            if (matchedPreferred.Count > 0)
            {
                recommendationReasons.Add($"Matches {matchedPreferred.Count} of {preferredSkills.Count} preferred skills: {string.Join(", ", matchedPreferred.Take(4))}.");
            }
        }

        // 3. Experience & Seniority
        var (experienceScore, expCompat, seniorityCompat) = EvaluateExperienceAndSeniority(
            profile, job, weights.ExperienceWeight, verificationNeeded, concerns, recommendationReasons);

        // 4. Title & Headline Relevance
        var titleScore = EvaluateTitleRelevance(
            profile, job, weights.TitleWeight, verificationNeeded, concerns, recommendationReasons);

        // 5. Work Mode / Remote Compatibility
        var effectiveWorkMode = ResolveEffectiveWorkMode(job);
        var (remoteScore, remoteCompat) = EvaluateWorkMode(
            profile, effectiveWorkMode, weights.RemoteWeight, verificationNeeded, concerns, recommendationReasons);

        // 6. Location Compatibility
        var (locationScore, locationCompat) = EvaluateLocation(
            profile, job, effectiveWorkMode, weights.LocationWeight, verificationNeeded, concerns);

        // 7. Employment Type Compatibility
        var (employmentScore, employmentCompat) = EvaluateEmploymentType(
            profile, job, weights.EmploymentTypeWeight, concerns);

        // 8. Notice Period & Compensation Transparency Notes
        var noticeCompat = EvaluateNoticePeriod(profile, job, verificationNeeded);
        var compCompat = EvaluateCompensation(profile, job, verificationNeeded, concerns);

        var breakdown = new MatchScoreBreakdown(
            RequiredSkillsScore: requiredScore,
            PreferredSkillsScore: preferredScore,
            ExperienceScore: experienceScore,
            TitleRelevanceScore: titleScore,
            LocationScore: locationScore,
            RemoteScore: remoteScore,
            EmploymentTypeScore: employmentScore);

        var totalWeight = weights.RequiredSkillWeight + weights.PreferredSkillWeight +
                          weights.ExperienceWeight + weights.TitleWeight +
                          weights.LocationWeight + weights.RemoteWeight +
                          weights.EmploymentTypeWeight;

        var rawEarned = requiredScore + preferredScore + experienceScore + titleScore +
                        locationScore + remoteScore + employmentScore;

        var score = totalWeight <= 0
            ? 0
            : Math.Clamp((int)Math.Round(rawEarned * 100.0 / totalWeight), 0, 100);

        var explanation = BuildExplanation(
            score,
            matchedRequired,
            requiredSkills,
            matchedPreferred,
            preferredSkills,
            expCompat,
            remoteCompat,
            locationCompat,
            verificationNeeded);

        return new JobMatchResult(
            Job: job,
            Score: score,
            MatchedSkills: matchedRequired,
            MissingSkills: missingRequired,
            Explanation: explanation,
            PreferredMatchedSkills: matchedPreferred,
            ExperienceCompatibility: expCompat,
            SeniorityCompatibility: seniorityCompat,
            LocationCompatibility: locationCompat,
            RemoteCompatibility: remoteCompat,
            EmploymentTypeCompatibility: employmentCompat,
            NoticePeriodCompatibility: noticeCompat,
            CompensationCompatibility: compCompat,
            VerificationNeeded: verificationNeeded,
            Concerns: concerns,
            RecommendationReasons: recommendationReasons,
            Breakdown: breakdown);
    }

    public async Task<JobAiMatchInsight> AnalyzeMatchWithAiAsync(
        Guid jobId,
        AiAssistantService ai,
        CancellationToken ct = default)
    {
        var job = await db.JobPostings.FirstOrDefaultAsync(x => x.Id == jobId, ct)
            ?? throw new KeyNotFoundException($"Job posting '{jobId}' was not found.");

        var profile = await db.CandidateProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new CandidateProfile { Id = 1 };

        var primaryResume = await db.ResumeDocuments
            .AsNoTracking()
            .OrderByDescending(x => x.IsPrimary)
            .ThenByDescending(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(ct);

        var weights = await LoadMatchingPreferencesAsync(ct);
        var deterministic = EvaluateJobMatch(profile, job, weights);

        var candidateContext = AiAssistantService.BuildCandidateFactContext(profile, primaryResume);
        var vacancyContext = AiAssistantService.BuildVacancyFactContext(job);

        var vacancyPrompt =
            $"Analyze the following job posting strictly from the provided text and metadata. " +
            $"Extract a concise role summary, seniority level, minimum years of experience (0 if unspecified), " +
            $"required skills, preferred skills, key responsibilities, and any ambiguities or missing details.\n\n" +
            $"VACANCY DATA:\n{vacancyContext}";

        using var vacancyDoc = await ai.InvokeStructuredWorkflowAsync(
            workflow: "VacancyAnalysis",
            prompt: vacancyPrompt,
            systemInstruction: "You analyze job vacancies accurately using only the provided posting text. Never invent requirements not present in the vacancy.",
            jsonSchema: AiPromptsAndSchemas.VacancyAnalysisSchema,
            thinkingLevel: "low",
            ct: ct);

        var vacancyAnalysisElement = vacancyDoc.RootElement.Clone();
        var vacancyAnalysisJson = vacancyAnalysisElement.GetRawText();

        var matchPrompt =
            $"Evaluate candidate-to-job alignment strictly using ONLY the verified candidate profile/resume facts and the vacancy data below. " +
            $"Do NOT fabricate skills, metrics, employers, or years of experience. Never claim or estimate hiring probability.\n\n" +
            $"CANDIDATE FACTS:\n{candidateContext}\n\n" +
            $"VACANCY DATA:\n{vacancyContext}\n\n" +
            $"VACANCY ANALYSIS:\n{vacancyAnalysisJson}\n\n" +
            $"DETERMINISTIC BREAKDOWN (Score={deterministic.Score}/100):\n" +
            $"Matched Required Skills: {string.Join(", ", deterministic.MatchedSkills)}\n" +
            $"Missing Required Skills: {string.Join(", ", deterministic.MissingSkills)}";

        using var matchDoc = await ai.InvokeStructuredWorkflowAsync(
            workflow: "CandidateJobMatching",
            prompt: matchPrompt,
            systemInstruction: "You are a candid career alignment analyst. Compare verified candidate evidence strictly against vacancy requirements, surface skill gaps and items needing verification, and suggest practical next steps.",
            jsonSchema: AiPromptsAndSchemas.CandidateJobMatchSchema,
            thinkingLevel: "medium",
            ct: ct);

        var candidateMatchElement = matchDoc.RootElement.Clone();
        var analyzedAt = DateTime.UtcNow;
        const string disclaimer = "AI insights and alignment scores evaluate evidence overlap based on available profile and posting facts only; they are not hiring probabilities.";

        var persistedPayload = new
        {
            analyzedAtUtc = analyzedAt,
            deterministicScore = deterministic.Score,
            vacancyAnalysis = vacancyAnalysisElement,
            candidateMatch = candidateMatchElement,
            disclaimer
        };

        job.AiMatchAnalysisJson = JsonSerializer.Serialize(persistedPayload);
        await db.SaveChangesAsync(ct);

        logger?.LogInformation("Completed AI job match analysis for JobPostingId={JobId} (DeterministicScore={Score}).", job.Id, deterministic.Score);

        return new JobAiMatchInsight(
            JobPostingId: job.Id,
            AnalyzedAtUtc: analyzedAt,
            VacancyAnalysis: vacancyAnalysisElement,
            CandidateMatch: candidateMatchElement,
            DeterministicMatch: deterministic,
            Disclaimer: disclaimer);
    }

    private async Task<MatchingPreferencesDto> LoadMatchingPreferencesAsync(CancellationToken ct)
    {
        var settings = await db.WorkspaceSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (settings is null || string.IsNullOrWhiteSpace(settings.MatchingWeightsJson))
            return DefaultPreferences;

        try
        {
            var parsed = JsonSerializer.Deserialize<MatchingPreferencesDto>(settings.MatchingWeightsJson, JsonOptions);
            return parsed is null ? DefaultPreferences : SanitizeWeights(parsed);
        }
        catch (JsonException)
        {
            return DefaultPreferences;
        }
    }

    private static MatchingPreferencesDto SanitizeWeights(MatchingPreferencesDto raw)
    {
        var sanitized = new MatchingPreferencesDto(
            RequiredSkillWeight: Math.Max(0, raw.RequiredSkillWeight),
            PreferredSkillWeight: Math.Max(0, raw.PreferredSkillWeight),
            ExperienceWeight: Math.Max(0, raw.ExperienceWeight),
            TitleWeight: Math.Max(0, raw.TitleWeight),
            LocationWeight: Math.Max(0, raw.LocationWeight),
            RemoteWeight: Math.Max(0, raw.RemoteWeight),
            EmploymentTypeWeight: Math.Max(0, raw.EmploymentTypeWeight),
            MinimumScoreFilter: Math.Clamp(raw.MinimumScoreFilter, 0, 100));

        var sum = sanitized.RequiredSkillWeight + sanitized.PreferredSkillWeight +
                  sanitized.ExperienceWeight + sanitized.TitleWeight +
                  sanitized.LocationWeight + sanitized.RemoteWeight +
                  sanitized.EmploymentTypeWeight;

        return sum == 0 ? DefaultPreferences : sanitized;
    }

    private static HashSet<string> BuildNormalizedSkillSet(CandidateProfile profile)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (profile.Skills is not null)
        {
            foreach (var s in profile.Skills)
            {
                var norm = SkillTaxonomy.NormalizeSkill(s);
                if (!string.IsNullOrWhiteSpace(norm))
                    set.Add(norm);
            }
        }
        return set;
    }

    private static List<string> NormalizeDistinctList(IEnumerable<string>? items)
    {
        if (items is null) return [];
        return items
            .Select(SkillTaxonomy.NormalizeSkill)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static (int Score, string ExperienceCompat, string SeniorityCompat) EvaluateExperienceAndSeniority(
        CandidateProfile profile,
        JobPosting job,
        int weight,
        List<string> verificationNeeded,
        List<string> concerns,
        List<string> recommendationReasons)
    {
        var candidateYears = Math.Max(0, profile.YearsExperience);
        var candidateTier = InferCandidateSeniorityTier(candidateYears, profile.Headline);
        var jobTier = MapExperienceLevelToTier(job.ExperienceLevel);
        var seniorityCompat = DetermineSeniorityCompatibility(candidateTier, jobTier);

        if (job.MinYearsExperience is { } minYears)
        {
            if (candidateYears <= 0)
            {
                verificationNeeded.Add($"Posting asks for {minYears:0.#}+ years of experience; confirm your years of experience on your profile.");
                return ((int)Math.Round(weight * 0.35), "VerificationNeeded", seniorityCompat);
            }

            if (candidateYears >= minYears)
            {
                if (jobTier == 1 && candidateYears >= 6)
                {
                    concerns.Add($"Posting targets entry-level ({minYears:0.#}+ yrs) while your profile shows {candidateYears:0.#} years.");
                    return ((int)Math.Round(weight * 0.75), "Overqualified", seniorityCompat);
                }

                recommendationReasons.Add($"Meets experience requirement ({candidateYears:0.#} yrs vs {minYears:0.#}+ yrs listed).");
                return (weight, "Aligned", seniorityCompat);
            }

            var deficit = minYears - candidateYears;
            if (deficit <= 1.5)
            {
                verificationNeeded.Add($"Slightly below listed {minYears:0.#} years experience ({candidateYears:0.#} yrs on profile); highlight directly relevant impact.");
                return ((int)Math.Round(weight * 0.70), "NearMatch", seniorityCompat);
            }

            var ratio = Math.Clamp(candidateYears / minYears, 0.15, 0.65);
            concerns.Add($"Posting lists {minYears:0.#}+ years of experience while your profile lists {candidateYears:0.#} years.");
            return ((int)Math.Round(weight * ratio), "Gap", seniorityCompat);
        }

        if (jobTier > 0)
        {
            if (candidateYears <= 0 && string.IsNullOrWhiteSpace(profile.Headline))
            {
                verificationNeeded.Add($"Posting indicates '{job.ExperienceLevel}' seniority; verify your experience level on your profile.");
                return ((int)Math.Round(weight * 0.40), "VerificationNeeded", seniorityCompat);
            }

            var diff = Math.Abs(candidateTier - jobTier);
            if (diff == 0)
            {
                recommendationReasons.Add($"Seniority aligns with '{job.ExperienceLevel}' target.");
                return (weight, "Aligned", seniorityCompat);
            }
            if (diff == 1)
            {
                verificationNeeded.Add($"Seniority is adjacent to '{job.ExperienceLevel}' expectations; confirm scope and ownership fit.");
                return ((int)Math.Round(weight * 0.65), candidateTier > jobTier ? "AboveTarget" : "NearMatch", seniorityCompat);
            }

            concerns.Add($"Posting seniority '{job.ExperienceLevel}' differs notably from your current profile seniority.");
            return ((int)Math.Round(weight * 0.25), candidateTier > jobTier ? "Overqualified" : "Gap", seniorityCompat);
        }

        verificationNeeded.Add("Experience years and seniority level were not explicitly specified in the posting.");
        return ((int)Math.Round(weight * 0.55), "VerificationNeeded", "Unspecified");
    }

    private static int InferCandidateSeniorityTier(double years, string? headline)
    {
        if (years >= 8) return 4;
        if (years >= 5) return 3;
        if (years >= 2) return 2;
        if (years > 0) return 1;

        if (!string.IsNullOrWhiteSpace(headline))
        {
            var level = SkillTaxonomy.ExtractExperienceLevel(headline, null);
            var tier = MapExperienceLevelToTier(level);
            if (tier > 0) return tier;
        }
        return 2; // Neutral default when neither years nor headline seniority is set
    }

    private static int MapExperienceLevelToTier(string? level) =>
        (level ?? "").Trim().ToLowerInvariant() switch
        {
            "entry" => 1,
            "mid" => 2,
            "senior" => 3,
            "staff/lead" => 4,
            _ => 0
        };

    private static string DetermineSeniorityCompatibility(int candidateTier, int jobTier)
    {
        if (jobTier == 0) return "Unspecified";
        if (candidateTier == jobTier) return "Aligned";
        return candidateTier > jobTier ? "AboveTarget" : "BelowTarget";
    }

    private static int EvaluateTitleRelevance(
        CandidateProfile profile,
        JobPosting job,
        int weight,
        List<string> verificationNeeded,
        List<string> concerns,
        List<string> recommendationReasons)
    {
        var targets = new List<string>();
        if (profile.PreferredJobTitles is not null)
            targets.AddRange(profile.PreferredJobTitles.Where(t => !string.IsNullOrWhiteSpace(t)));
        if (!string.IsNullOrWhiteSpace(profile.Headline))
            targets.Add(profile.Headline);

        if (targets.Count == 0)
        {
            verificationNeeded.Add("Add preferred job titles or a headline on your profile to improve role-title relevance scoring.");
            return (int)Math.Round(weight * 0.40);
        }

        var jobTitleLower = job.Title.Trim().ToLowerInvariant();
        if (targets.Any(t => jobTitleLower.Contains(t.Trim().ToLowerInvariant(), StringComparison.Ordinal) ||
                             t.Trim().ToLowerInvariant().Contains(jobTitleLower, StringComparison.Ordinal)))
        {
            recommendationReasons.Add($"Job title '{job.Title}' closely matches your target role.");
            return weight;
        }

        var jobTokens = ExtractMeaningfulTokens(job.Title);
        if (jobTokens.Count == 0)
            return (int)Math.Round(weight * 0.40);

        double bestOverlap = 0;
        foreach (var target in targets)
        {
            var targetTokens = ExtractMeaningfulTokens(target);
            if (targetTokens.Count == 0) continue;

            var overlapCount = jobTokens.Intersect(targetTokens, StringComparer.OrdinalIgnoreCase).Count();
            var unionMin = Math.Min(jobTokens.Count, targetTokens.Count);
            var ratio = (double)overlapCount / unionMin;
            if (ratio > bestOverlap) bestOverlap = ratio;
        }

        if (bestOverlap >= 0.5)
        {
            recommendationReasons.Add($"Role title '{job.Title}' overlaps well with your headline/target roles.");
            return (int)Math.Round(weight * Math.Min(0.95, 0.4 + bestOverlap * 0.55));
        }

        if (bestOverlap > 0)
            return (int)Math.Round(weight * 0.35);

        concerns.Add($"Role title '{job.Title}' has low keyword overlap with your preferred titles/headline.");
        return 0;
    }

    private static string ResolveEffectiveWorkMode(JobPosting job)
    {
        if (!string.IsNullOrWhiteSpace(job.WorkMode) && !job.WorkMode.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return job.WorkMode;

        if (job.IsRemote)
            return "Remote";

        return SkillTaxonomy.ExtractWorkMode(job.Title, job.Location, job.Description, null);
    }

    private static (int Score, string Compatibility) EvaluateWorkMode(
        CandidateProfile profile,
        string effectiveWorkMode,
        int weight,
        List<string> verificationNeeded,
        List<string> concerns,
        List<string> recommendationReasons)
    {
        var preferredModes = new HashSet<string>(
            (profile.PreferredWorkModes ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()),
            StringComparer.OrdinalIgnoreCase);

        if (profile.RemotePreferred)
            preferredModes.Add("Remote");

        if (preferredModes.Count == 0)
            preferredModes.Add("Remote");

        if (effectiveWorkMode.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            verificationNeeded.Add("Work mode (Remote / Hybrid / Onsite) is not clearly specified; confirm with the employer.");
            return ((int)Math.Round(weight * 0.50), "Unspecified");
        }

        if (preferredModes.Contains(effectiveWorkMode))
        {
            recommendationReasons.Add($"Work mode ({effectiveWorkMode}) matches your preference.");
            return (weight, "Aligned");
        }

        if (effectiveWorkMode.Equals("Hybrid", StringComparison.OrdinalIgnoreCase) && preferredModes.Contains("Remote"))
        {
            concerns.Add("Role is Hybrid while your profile prefers Remote.");
            return ((int)Math.Round(weight * 0.40), "Partial");
        }

        concerns.Add($"Role work mode is {effectiveWorkMode}, which differs from your preferred modes ({string.Join(", ", preferredModes)}).");
        return (0, "Mismatch");
    }

    private static (int Score, string Compatibility) EvaluateLocation(
        CandidateProfile profile,
        JobPosting job,
        string effectiveWorkMode,
        int weight,
        List<string> verificationNeeded,
        List<string> concerns)
    {
        var candidateLocations = (profile.Locations ?? [])
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Trim())
            .ToList();

        var jobLoc = (job.Location ?? "").Trim();
        var isRemoteRole = effectiveWorkMode.Equals("Remote", StringComparison.OrdinalIgnoreCase) || job.IsRemote;

        if (isRemoteRole)
        {
            if (string.IsNullOrWhiteSpace(jobLoc) || IsUnrestrictedRemoteLabel(jobLoc))
                return (weight, "RemoteFlexible");

            if (candidateLocations.Count == 0 || candidateLocations.Any(c => LocationsMatch(c, jobLoc)))
                return (weight, "Compatible");

            verificationNeeded.Add($"Remote role lists location constraint '{jobLoc}'; verify regional and work-authorization eligibility.");
            return ((int)Math.Round(weight * 0.50), "VerificationNeeded");
        }

        if (candidateLocations.Count == 0)
        {
            verificationNeeded.Add("Add preferred locations to your profile to verify location compatibility.");
            return ((int)Math.Round(weight * 0.40), "VerificationNeeded");
        }

        if (string.IsNullOrWhiteSpace(jobLoc))
        {
            verificationNeeded.Add("Vacancy location is not specified; verify whether on-site presence is required.");
            return ((int)Math.Round(weight * 0.40), "VerificationNeeded");
        }

        if (candidateLocations.Any(c => LocationsMatch(c, jobLoc)))
            return (weight, "Compatible");

        concerns.Add($"Listed location '{jobLoc}' does not match your preferred locations ({string.Join(", ", candidateLocations)}).");
        return (0, "LocationMismatch");
    }

    private static bool IsUnrestrictedRemoteLabel(string jobLocation)
    {
        var lower = jobLocation.ToLowerInvariant();
        return lower is "remote" or "anywhere" or "worldwide" or "global" or "fully remote" or "remote - anywhere";
    }

    private static bool LocationsMatch(string candidateLocation, string jobLocation)
    {
        if (candidateLocation.Equals("Remote", StringComparison.OrdinalIgnoreCase) &&
            jobLocation.Contains("remote", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (jobLocation.Contains(candidateLocation, StringComparison.OrdinalIgnoreCase) ||
            candidateLocation.Contains(jobLocation, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (LocationAliases.TryGetValue(candidateLocation, out var aliases))
        {
            return aliases.Any(alias => jobLocation.Contains(alias, StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    private static (int Score, string Compatibility) EvaluateEmploymentType(
        CandidateProfile profile,
        JobPosting job,
        int weight,
        List<string> concerns)
    {
        var preferredTypes = (profile.EmploymentTypes ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToList();

        if (preferredTypes.Count == 0)
            preferredTypes = ["Full-time"];

        var jobType = string.IsNullOrWhiteSpace(job.EmploymentType) ? "Full-time" : job.EmploymentType.Trim();
        if (preferredTypes.Any(t => t.Equals(jobType, StringComparison.OrdinalIgnoreCase)))
            return (weight, "Aligned");

        concerns.Add($"Employment type '{jobType}' differs from your preferred types ({string.Join(", ", preferredTypes)}).");
        return (0, "Mismatch");
    }

    private static string EvaluateNoticePeriod(
        CandidateProfile profile,
        JobPosting job,
        List<string> verificationNeeded)
    {
        var hasNotice = !string.IsNullOrWhiteSpace(profile.NoticePeriod);
        var mentionsImmediate = !string.IsNullOrWhiteSpace(job.Description) &&
                                ImmediateStartRegex().IsMatch(job.Description);

        if (!hasNotice)
        {
            verificationNeeded.Add("Notice period is not specified on your profile; confirm start availability.");
            return "VerificationNeeded";
        }

        var notice = profile.NoticePeriod!.Trim();
        if (mentionsImmediate && !ImmediateNoticeRegex().IsMatch(notice))
        {
            verificationNeeded.Add($"Posting mentions immediate availability; verify compatibility with your notice period ({notice}).");
            return "VerificationNeeded";
        }

        return $"Provided ({notice})";
    }

    private static string EvaluateCompensation(
        CandidateProfile profile,
        JobPosting job,
        List<string> verificationNeeded,
        List<string> concerns)
    {
        var hasJobComp = !string.IsNullOrWhiteSpace(job.CompensationText);
        var hasExpected = !string.IsNullOrWhiteSpace(profile.ExpectedSalary);

        if (hasJobComp && hasExpected)
        {
            var maxOffered = ExtractUpperCompensationNumber(job.CompensationText!);
            var minExpected = ExtractUpperCompensationNumber(profile.ExpectedSalary!);
            if (maxOffered is > 1000 && minExpected is > 1000 && maxOffered < minExpected * 0.85)
            {
                concerns.Add($"Listed compensation ({job.CompensationText}) appears lower than your expected salary ({profile.ExpectedSalary}); confirm currency and total package.");
                return $"BelowExpected ({job.CompensationText} vs {profile.ExpectedSalary})";
            }

            return $"Disclosed ({job.CompensationText}) — compare currency/benefits against {profile.ExpectedSalary}";
        }

        if (hasJobComp)
        {
            verificationNeeded.Add($"Vacancy lists compensation ({job.CompensationText}); add expected salary on your profile to compare.");
            return $"Disclosed ({job.CompensationText})";
        }

        if (hasExpected)
        {
            verificationNeeded.Add($"Compensation was not disclosed in the posting; confirm alignment with your expectation ({profile.ExpectedSalary}).");
            return "NotDisclosed";
        }

        return "NotDisclosed";
    }

    private static double? ExtractUpperCompensationNumber(string text)
    {
        var matches = CompNumberRegex().Matches(text);
        if (matches.Count == 0) return null;

        double max = 0;
        foreach (Match m in matches)
        {
            var rawDigits = m.Groups[1].Value.Replace(",", "", StringComparison.Ordinal);
            if (!double.TryParse(rawDigits, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                continue;
            if (m.Groups[2].Success) val *= 1000;
            if (val > max) max = val;
        }

        return max > 0 ? max : null;
    }

    private static HashSet<string> ExtractMeaningfulTokens(string text)
    {
        return TokenSplitRegex()
            .Matches(text.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(t => t.Length >= 2 && !TitleStopWords.Contains(t))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string BuildExplanation(
        int score,
        List<string> matchedRequired,
        List<string> requiredSkills,
        List<string> matchedPreferred,
        List<string> preferredSkills,
        string experienceCompat,
        string remoteCompat,
        string locationCompat,
        List<string> verificationNeeded)
    {
        var parts = new List<string>
        {
            requiredSkills.Count == 0
                ? "No structured required skills were detected in the posting"
                : $"Matched {matchedRequired.Count} of {requiredSkills.Count} required skills"
        };

        if (preferredSkills.Count > 0)
            parts.Add($"matched {matchedPreferred.Count} of {preferredSkills.Count} preferred skills");

        parts.Add($"experience: {experienceCompat}");
        parts.Add($"work mode: {remoteCompat}");
        parts.Add($"location: {locationCompat}");

        if (verificationNeeded.Count > 0)
            parts.Add($"{verificationNeeded.Count} item(s) flagged for manual verification");

        return $"Alignment score {score}/100 ({string.Join("; ", parts)}). Note: this alignment score reflects profile-to-vacancy criteria coverage, not a hiring probability.";
    }

    [GeneratedRegex(@"[a-zA-Z0-9+#.]+")]
    private static partial Regex TokenSplitRegex();

    [GeneratedRegex(@"(?i)\b(?:immediate(?:ly)?\s+(?:available|joiner|start)|urgent\s+(?:joiner|hire)|start\s+immediately)\b")]
    private static partial Regex ImmediateStartRegex();

    [GeneratedRegex(@"(?i)\b(?:immediate|0\s*days?|1\s*week|7\s*days?|serving\s+notice)\b")]
    private static partial Regex ImmediateNoticeRegex();

    [GeneratedRegex(@"(?i)(\d+(?:,\d{3})*(?:\.\d+)?)\s*(k\b)?")]
    private static partial Regex CompNumberRegex();
}
