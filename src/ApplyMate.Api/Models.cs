namespace ApplyMate.Api;

public sealed class CandidateProfile
{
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
}

public sealed class ResumeDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FileName { get; set; } = "";
    public string StoragePath { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int SizeBytes { get; set; }
    public string ExtractedText { get; set; } = "";
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class JobPosting
{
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
}

public sealed class JobApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobPostingId { get; set; }
    public JobPosting? JobPosting { get; set; }
    public Guid? ResumeDocumentId { get; set; }
    public string Status { get; set; } = "Prepared";
    public string Notes { get; set; } = "";
    public string CoverLetter { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed record CandidateProfileRequest(
    string FullName, string Email, string Phone, string Headline, string Summary,
    double YearsExperience, List<string> Skills, List<string> Locations,
    bool RemotePreferred, string? NoticePeriod, string? ExpectedSalary,
    string? EmploymentHistoryJson, string? EducationJson);

public sealed record JobDiscoveryRequest(List<string> GreenhouseBoards, List<string> LeverBoards);
public sealed record CreateApplicationRequest(Guid JobPostingId, Guid? ResumeDocumentId, string? Notes, string? CoverLetter);
public sealed record UpdateApplicationRequest(string Status, string? Notes);
public sealed record ResumeParseResult(string FullName, string Email, string Phone, string Headline, string Summary,
    double YearsExperience, List<string> Skills, List<string> Locations, string EmploymentHistoryJson, string EducationJson,
    string? Warning);
public sealed record JobMatchResult(JobPosting Job, int Score, IReadOnlyList<string> MatchedSkills,
    IReadOnlyList<string> MissingSkills, string Explanation);
