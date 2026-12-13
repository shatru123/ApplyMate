namespace ApplyMate.Api;

// Error & API metadata contracts
public sealed record ApiErrorResponse(
    string Error,
    string Code,
    string CorrelationId,
    IDictionary<string, string[]>? ValidationErrors = null);

// Profile contracts (backwards compatible 13-arg positional constructor + optional Phase 2 fields)
public sealed record CandidateProfileRequest(
    string FullName,
    string Email,
    string Phone,
    string Headline,
    string Summary,
    double YearsExperience,
    List<string> Skills,
    List<string> Locations,
    bool RemotePreferred,
    string? NoticePeriod,
    string? ExpectedSalary,
    string? EmploymentHistoryJson,
    string? EducationJson,
    List<string>? PreferredWorkModes = null,
    List<string>? PreferredJobTitles = null,
    List<string>? EmploymentTypes = null,
    string? CurrentCompensation = null,
    string? WorkAuthorization = null,
    string? LinkedInUrl = null,
    string? GitHubUrl = null,
    string? PortfolioUrl = null,
    string? SkillDetailsJson = null,
    string? ProjectsJson = null,
    string? AchievementsJson = null,
    string? CertificationsJson = null);

public sealed record ProfileCompletenessDto(
    int Score,
    IReadOnlyList<string> CompletedSections,
    IReadOnlyList<string> MissingSections,
    IReadOnlyList<string> NextRecommendedSteps);

public sealed record CandidateProfileResponse(
    int Id,
    string FullName,
    string Email,
    string Phone,
    string Headline,
    string Summary,
    double YearsExperience,
    List<string> Skills,
    List<string> Locations,
    string EmploymentHistoryJson,
    string EducationJson,
    bool RemotePreferred,
    string? NoticePeriod,
    string? ExpectedSalary,
    DateTime UpdatedAtUtc,
    List<string> PreferredWorkModes,
    List<string> PreferredJobTitles,
    List<string> EmploymentTypes,
    string? CurrentCompensation,
    string? WorkAuthorization,
    string? LinkedInUrl,
    string? GitHubUrl,
    string? PortfolioUrl,
    string SkillDetailsJson,
    string ProjectsJson,
    string AchievementsJson,
    string CertificationsJson,
    ProfileCompletenessDto Completeness,
    int PendingSuggestionsCount);

public sealed record ReviewSuggestionRequest(bool Approve, string? OverrideValueJson = null);

// Resume contracts (backwards compatible 11-arg ResumeParseResult + extended metadata)
public sealed record ResumeParseResult(
    string FullName,
    string Email,
    string Phone,
    string Headline,
    string Summary,
    double YearsExperience,
    List<string> Skills,
    List<string> Locations,
    string EmploymentHistoryJson,
    string EducationJson,
    string? Warning,
    string ProjectsJson = "[]",
    string AchievementsJson = "[]",
    string CertificationsJson = "[]",
    List<string>? PreferredJobTitles = null,
    List<string>? MissingOrUncertainFields = null,
    string ParseSource = "Fallback");

public sealed record UpdateResumeMetadataRequest(string? VersionLabel, string? TargetRole, bool? IsPrimary);
public sealed record CreateTailoredResumeRequest(Guid JobPostingId, Guid? SourceResumeDocumentId = null);
public sealed record UpdateTailoredResumeRequest(string? Title, string? RenderedMarkdown, string? ContentJson = null);

// Job discovery & matching contracts (backwards compatible 2-arg JobDiscoveryRequest + 5-arg JobMatchResult)
public sealed record JobDiscoveryRequest(
    List<string> GreenhouseBoards,
    List<string> LeverBoards,
    List<string>? AshbyBoards = null,
    List<string>? SmartRecruitersBoards = null,
    bool IncludeRemotive = false,
    bool UseSavedSources = false,
    string? Keywords = null,
    string? Location = null,
    bool? RemoteOnly = null,
    bool IncludeAdzuna = false,
    bool IncludeJooble = false);

public sealed record CreateJobSourceRequest(
    string Provider,
    string BoardSlug,
    string? DisplayName = null,
    bool Enabled = true,
    string? DefaultKeywords = null);

public sealed record UpdateJobSourceRequest(
    string? DisplayName,
    bool? Enabled,
    string? DefaultKeywords);

public sealed record ProviderSyncReport(
    string Provider,
    string BoardSlug,
    bool Succeeded,
    int FetchedCount,
    string? ErrorMessage);

public sealed record MatchScoreBreakdown(
    int RequiredSkillsScore,
    int PreferredSkillsScore,
    int ExperienceScore,
    int TitleRelevanceScore,
    int LocationScore,
    int RemoteScore,
    int EmploymentTypeScore);

public sealed record JobMatchResult(
    JobPosting Job,
    int Score,
    IReadOnlyList<string> MatchedSkills,
    IReadOnlyList<string> MissingSkills,
    string Explanation,
    IReadOnlyList<string>? PreferredMatchedSkills = null,
    string? ExperienceCompatibility = null,
    string? SeniorityCompatibility = null,
    string? LocationCompatibility = null,
    string? RemoteCompatibility = null,
    string? EmploymentTypeCompatibility = null,
    string? NoticePeriodCompatibility = null,
    string? CompensationCompatibility = null,
    IReadOnlyList<string>? VerificationNeeded = null,
    IReadOnlyList<string>? Concerns = null,
    IReadOnlyList<string>? RecommendationReasons = null,
    MatchScoreBreakdown? Breakdown = null);

public sealed record DismissJobRequest(string? Reason = null);
public sealed record MatchingPreferencesDto(
    int RequiredSkillWeight,
    int PreferredSkillWeight,
    int ExperienceWeight,
    int TitleWeight,
    int LocationWeight,
    int RemoteWeight,
    int EmploymentTypeWeight,
    int MinimumScoreFilter);

// Application tracking contracts (backwards compatible 4-arg Create & 2-arg Update)
public sealed record CreateApplicationRequest(
    Guid JobPostingId,
    Guid? ResumeDocumentId,
    string? Notes,
    string? CoverLetter,
    string? InitialStage = null,
    Guid? TailoredResumeId = null,
    string? RoleCategory = null);

public sealed record UpdateApplicationRequest(
    string Status,
    string? Notes,
    string? CoverLetter = null,
    Guid? ResumeDocumentId = null,
    Guid? TailoredResumeId = null,
    DateTime? FollowUpAtUtc = null,
    DateTime? InterviewAtUtc = null,
    string? RecruiterName = null,
    string? RecruiterEmail = null,
    string? RecruiterNotes = null,
    string? CompensationDetails = null,
    string? RoleCategory = null,
    string? ApplicationAnswersJson = null,
    string? OutreachDraftsJson = null);

public sealed record CreateFollowUpTaskRequest(string Title, DateTime DueAtUtc, string? Notes = null);
public sealed record UpdateFollowUpTaskRequest(bool? IsCompleted, string? Title = null, DateTime? DueAtUtc = null, string? Notes = null);

// AI Assistant contracts
public sealed record GenerateProfileSummaryRequest(string? TargetRole = null, string? Tone = null);
public sealed record ScreeningQuestionRequest(Guid? JobApplicationId, Guid? JobPostingId, string Question);
public sealed record SaveApplicationAnswerRequest(string Question, string ApprovedAnswer, string? DraftAnswer = null, List<string>? VerifiedFactsUsed = null, List<string>? AssumptionsOrMissing = null);
public sealed record DraftOutreachRequest(Guid? JobApplicationId, Guid? JobPostingId, string DraftType, string? RecipientName = null, string? AdditionalContext = null);
public sealed record AnalyzeJobMatchRequest(Guid JobPostingId);

// Interview preparation contracts
public sealed record GenerateInterviewPrepRequest(Guid? JobApplicationId, Guid? JobPostingId, List<string>? Categories = null, int CountPerCategory = 2);
public sealed record CreateInterviewPrepItemRequest(Guid? JobApplicationId, Guid? JobPostingId, string Category, string Question, string? CandidateDraftAnswer = null, string? Notes = null);
public sealed record UpdateInterviewPrepItemRequest(string? CandidateDraftAnswer, string? Notes, bool? IsSaved);
public sealed record EvaluateInterviewAnswerRequest(string Answer);

// Data management & settings contracts
public sealed record UpdateWorkspaceSettingsRequest(
    MatchingPreferencesDto? MatchingWeights,
    Dictionary<string, string[]>? AllowedStageTransitions,
    int? RetentionDays,
    int? AutoMarkStaleAfterDays,
    bool? PreferInteractionsApi);

public sealed record ConfirmResetRequest(bool Confirm, string ConfirmationPhrase);
