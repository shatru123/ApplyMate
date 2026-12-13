using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace ApplyMate.Api;

public static class ApplicationStages
{
    public const string Discovered = "Discovered";
    public const string Interested = "Interested";
    public const string Saved = "Saved";
    public const string Preparing = "Preparing";
    public const string ReadyForReview = "ReadyForReview";
    public const string Applied = "Applied";
    public const string Assessment = "Assessment";
    public const string RecruiterScreening = "RecruiterScreening";
    public const string Interview = "Interview";
    public const string Offer = "Offer";
    public const string Rejected = "Rejected";
    public const string Withdrawn = "Withdrawn";

    public static readonly IReadOnlyList<string> All =
    [
        Discovered, Interested, Saved, Preparing, ReadyForReview,
        Applied, Assessment, RecruiterScreening, Interview, Offer, Rejected, Withdrawn
    ];

    public static readonly IReadOnlyDictionary<string, string[]> DefaultTransitions =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            [Discovered] = [Interested, Saved, Preparing, Withdrawn],
            [Interested] = [Saved, Preparing, Withdrawn],
            [Saved] = [Preparing, ReadyForReview, Withdrawn],
            [Preparing] = [Saved, ReadyForReview, Applied, Rejected, Withdrawn],
            [ReadyForReview] = [Preparing, Applied, Rejected, Withdrawn],
            [Applied] = [Assessment, RecruiterScreening, Interview, Offer, Rejected, Withdrawn],
            [Assessment] = [RecruiterScreening, Interview, Offer, Rejected, Withdrawn],
            [RecruiterScreening] = [Assessment, Interview, Offer, Rejected, Withdrawn],
            [Interview] = [Assessment, Offer, Rejected, Withdrawn],
            [Offer] = [Withdrawn, Rejected],
            [Rejected] = [Preparing],
            [Withdrawn] = [Preparing, Saved]
        };

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var compact = raw.Trim().Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (compact.Equals("Prepared", StringComparison.OrdinalIgnoreCase))
            return Preparing;
        return All.FirstOrDefault(s => s.Equals(compact, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class CandidateProfile : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; } = WorkspaceContext.LocalWorkspaceId;
    public int Id { get; set; } = 1;
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Summary { get; set; } = "";
    public double YearsExperience { get; set; }
    public List<string> Skills { get; set; } = [];
    public List<string> Locations { get; set; } = [];
    public string EmploymentHistoryJson { get; set; } = "[]";
    public string EducationJson { get; set; } = "[]";
    public bool RemotePreferred { get; set; } = true;
    public string? NoticePeriod { get; set; }
    public string? ExpectedSalary { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Extended profile fields (Phase 2)
    public List<string> PreferredWorkModes { get; set; } = ["Remote"];
    public List<string> PreferredJobTitles { get; set; } = [];
    public List<string> EmploymentTypes { get; set; } = ["Full-time"];
    public string? CurrentCompensation { get; set; }
    public string? WorkAuthorization { get; set; }
    public string? LinkedInUrl { get; set; }
    public string? GitHubUrl { get; set; }
    public string? PortfolioUrl { get; set; }
    public string SkillDetailsJson { get; set; } = "[]";
    public string ProjectsJson { get; set; } = "[]";
    public string AchievementsJson { get; set; } = "[]";
    public string CertificationsJson { get; set; } = "[]";
}

public sealed class CandidateSuggestion : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ResumeDocumentId { get; set; }
    public string FieldName { get; set; } = "";
    public string SuggestedValueJson { get; set; } = "null";
    public string Rationale { get; set; } = "";
    public string ConfidenceNote { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAtUtc { get; set; }
}

public sealed class ResumeDocument : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FileName { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int SizeBytes { get; set; }
    public string ExtractedText { get; set; } = "";
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;

    // Extended resume version metadata (Phase 3)
    public string VersionLabel { get; set; } = "Uploaded Resume";
    public string? TargetRole { get; set; }
    public bool IsPrimary { get; set; }
    public string ParseStatus { get; set; } = "Completed";
    public string ParseSource { get; set; } = "Fallback";
    public string? ParseWarning { get; set; }
    public string ParsedProfileJson { get; set; } = "{}";
    public string FileSha256 { get; set; } = "";
}

public sealed class TailoredResume : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobPostingId { get; set; }
    public JobPosting? JobPosting { get; set; }
    public Guid? SourceResumeDocumentId { get; set; }
    public string Title { get; set; } = "";
    public string TargetRole { get; set; } = "";
    public string Company { get; set; } = "";
    public string VacancyAnalysisJson { get; set; } = "{}";
    public string ImprovementSuggestionsJson { get; set; } = "[]";
    public string ContentJson { get; set; } = "{}";
    public string RenderedMarkdown { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class JobSource : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Provider { get; set; } = "";
    public string BoardSlug { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string? DefaultKeywords { get; set; }
    // Per-run query context only. It is never persisted in the job-source table.
    [NotMapped]
    public string? SearchLocation { get; set; }
    public DateTime? LastSyncedAtUtc { get; set; }
    public string LastSyncStatus { get; set; } = "Never";
    public string? LastError { get; set; }
    public int LastJobCount { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class DiscoveryRun : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public string Status { get; set; } = "Running";
    public int SourcesAttempted { get; set; }
    public int JobsFetched { get; set; }
    public int JobsAdded { get; set; }
    public int JobsUpdated { get; set; }
    public int DuplicatesSkipped { get; set; }
    public int JobsMarkedStale { get; set; }
    public string ProviderReportsJson { get; set; } = "[]";
}

public sealed class JobPosting : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ExternalId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Company { get; set; } = "";
    public string Title { get; set; } = "";
    public string Location { get; set; } = "";
    public string Url { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsRemote { get; set; }
    public List<string> Skills { get; set; } = [];
    public DateTime DiscoveredAtUtc { get; set; } = DateTime.UtcNow;

    // Extended discovery and matching fields (Phase 5 & 6)
    public string CanonicalKey { get; set; } = "";
    public string CanonicalUrl { get; set; } = "";
    public string WorkMode { get; set; } = "Unknown";
    public string EmploymentType { get; set; } = "Full-time";
    public string ExperienceLevel { get; set; } = "Unspecified";
    public double? MinYearsExperience { get; set; }
    public string? CompensationText { get; set; }
    public List<string> PreferredSkills { get; set; } = [];
    public string RequirementsJson { get; set; } = "{}";
    public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsStale { get; set; }
    public bool IsSaved { get; set; }
    public DateTime? SavedAtUtc { get; set; }
    public bool IsDismissed { get; set; }
    public string? DismissReason { get; set; }
    public DateTime? DismissedAtUtc { get; set; }
    public string LinkStatus { get; set; } = "Valid";
    public string? AiMatchAnalysisJson { get; set; }

    // Provenance classification is derived from the provider key, not persisted.
    // Neither label is an assurance that an employer or vacancy is genuine.
    [NotMapped]
    public string SourceType => Source.ToLowerInvariant() switch
    {
        "greenhouse" or "lever" or "ashby" or "smartrecruiters" => "ATS-hosted board",
        "adzuna" or "jooble" or "remotive" => "Job aggregator",
        _ => "Unclassified source"
    };

    [NotMapped]
    public string SourceVerificationStatus
    {
        get
        {
            if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return "INSECURE_OR_INVALID_LINK";

            var host = uri.Host;
            var providerHostMatches = Source.ToLowerInvariant() switch
            {
                "greenhouse" => IsHostUnder(host, "greenhouse.io"),
                "lever" => IsHostUnder(host, "lever.co"),
                "ashby" => IsHostUnder(host, "ashbyhq.com"),
                "smartrecruiters" => IsHostUnder(host, "smartrecruiters.com"),
                _ => false
            };

            if (providerHostMatches) return "ATS_PROVIDER_DOMAIN_MATCH";
            if (Source.ToLowerInvariant() is "greenhouse" or "lever" or "ashby" or "smartrecruiters")
                return "ATS_REDIRECT_REQUIRES_REVIEW";
            if (Source.ToLowerInvariant() is "adzuna" or "jooble" or "remotive")
                return "AGGREGATOR_LISTING_REQUIRES_EMPLOYER_REVIEW";
            return "UNCLASSIFIED_SOURCE";
        }
    }

    [NotMapped]
    public string SourceTrustNote => SourceVerificationStatus switch
    {
        "ATS_PROVIDER_DOMAIN_MATCH" => "The destination host matches the configured ATS provider. This validates the job-board destination, not the employer's legal identity; review the employer and role before applying.",
        "ATS_REDIRECT_REQUIRES_REVIEW" => "The ATS returned an application link on another host. Check that the destination is linked from the employer's official careers page.",
        "AGGREGATOR_LISTING_REQUIRES_EMPLOYER_REVIEW" => "Aggregator listing only. Employer identity, vacancy freshness and final application destination have not been independently verified.",
        "INSECURE_OR_INVALID_LINK" => "The destination is missing, invalid or not HTTPS. Do not enter personal information until you locate a secure official vacancy page.",
        _ => "The source is not classified. Verify the employer, role and destination independently before applying."
    };

    private static bool IsHostUnder(string host, string registeredDomain) =>
        host.Equals(registeredDomain, StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("." + registeredDomain, StringComparison.OrdinalIgnoreCase);
}

public sealed class JobApplication : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobPostingId { get; set; }
    public JobPosting? JobPosting { get; set; }
    public Guid? ResumeDocumentId { get; set; }
    public string Status { get; set; } = ApplicationStages.Preparing;
    public string Notes { get; set; } = "";
    public string CoverLetter { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Extended application pipeline fields (Phase 7 & 8)
    public Guid? TailoredResumeId { get; set; }
    public DateTime? AppliedAtUtc { get; set; }
    public DateTime? FollowUpAtUtc { get; set; }
    public DateTime? InterviewAtUtc { get; set; }
    public string? RecruiterName { get; set; }
    public string? RecruiterEmail { get; set; }
    public string? RecruiterNotes { get; set; }
    public string? CompensationDetails { get; set; }
    public string? RoleCategory { get; set; }
    public string ApplicationAnswersJson { get; set; } = "[]";
    public string OutreachDraftsJson { get; set; } = "[]";
    public string AttachmentsJson { get; set; } = "[]";
}

public sealed class ApplicationEvent : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobApplicationId { get; set; }
    public string EventType { get; set; } = "";
    public string? FromStage { get; set; }
    public string? ToStage { get; set; }
    public string Summary { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class FollowUpTask : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobApplicationId { get; set; }
    public string Title { get; set; } = "";
    public DateTime DueAtUtc { get; set; }
    public bool IsCompleted { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string Notes { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class InterviewPrepItem : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? JobPostingId { get; set; }
    public Guid? JobApplicationId { get; set; }
    public string Category { get; set; } = "Technical";
    public string Question { get; set; } = "";
    public string StarOutlineJson { get; set; } = "{}";
    public string CandidateDraftAnswer { get; set; } = "";
    public string EvaluationFeedback { get; set; } = "";
    public int? EvaluationScore { get; set; }
    public string Notes { get; set; } = "";
    public bool IsSaved { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class WorkspaceSettings : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; } = WorkspaceContext.LocalWorkspaceId;
    public int Id { get; set; } = 1;
    public string MatchingWeightsJson { get; set; } =
        """{"requiredSkillWeight":45,"preferredSkillWeight":15,"experienceWeight":15,"titleWeight":10,"locationWeight":5,"remoteWeight":5,"employmentTypeWeight":5,"minimumScoreFilter":0}""";
    public string AllowedStageTransitionsJson { get; set; } = "{}";
    public int RetentionDays { get; set; } = 180;
    public int AutoMarkStaleAfterDays { get; set; } = 30;
    public bool PreferInteractionsApi { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AiUsageLog : IWorkspaceOwned
{
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Workflow { get; set; } = "";
    public string Model { get; set; } = "";
    public string ApiEndpoint { get; set; } = "interactions";
    public bool Success { get; set; }
    public string? ErrorCategory { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public int? ThoughtTokens { get; set; }
    public int? TotalTokens { get; set; }
    public long LatencyMs { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
