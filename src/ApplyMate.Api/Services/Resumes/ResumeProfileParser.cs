using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApplyMate.Api;

public interface IResumeProfileParser
{
    Task<ResumeParseResult> ParseAsync(string text, CancellationToken cancellationToken);
}

/// <summary>
/// Extracts structured candidate profile fields from resume text using Gemini Interactions API
/// with a deterministic fallback parser when Gemini is unconfigured or unavailable.
/// </summary>
public sealed partial class ResumeProfileParser(
    GeminiApiClient gemini,
    AiAssistantService ai,
    ILogger<ResumeProfileParser>? logger = null) : IResumeProfileParser
{
    private const int MaxResumePromptChars = 30_000;

    private static readonly string[] StandardSkillCatalog =
    [
        "C#", ".NET", ".NET Core", "ASP.NET", "ASP.NET Core", "Entity Framework", "EF Core", "Blazor",
        "Python", "Django", "FastAPI", "Flask", "Java", "Spring", "Spring Boot", "Kotlin", "Scala",
        "TypeScript", "JavaScript", "React", "Next.js", "Angular", "Vue.js", "Svelte", "Node.js", "Express",
        "C++", "Rust", "Swift", "Ruby", "Ruby on Rails", "PHP", "Laravel",
        "SQL", "PostgreSQL", "MySQL", "SQL Server", "T-SQL", "Oracle", "SQLite",
        "MongoDB", "Redis", "Cassandra", "Elasticsearch", "DynamoDB", "Cosmos DB",
        "GraphQL", "REST", "gRPC", "Microservices", "SignalR", "WebSockets",
        "Docker", "Kubernetes", "Helm", "Terraform", "Ansible", "Linux", "Bash", "PowerShell",
        "AWS", "Azure", "GCP", "Google Cloud", "Cloudflare",
        "CI/CD", "GitHub Actions", "GitLab CI", "Jenkins", "Azure DevOps", "Git",
        "Kafka", "RabbitMQ", "Spark", "Airflow", "dbt", "Snowflake", "BigQuery", "Databricks",
        "PyTorch", "TensorFlow", "Scikit-learn", "Pandas", "NumPy", "LangChain", "OpenAI", "Gemini", "LLM",
        "Machine Learning", "Deep Learning", "Data Engineering", "DevOps", "SRE",
        "Prometheus", "Grafana", "OpenTelemetry", "Datadog",
        "Playwright", "Selenium", "xUnit", "NUnit", "Jest", "Vitest", "Cypress",
        "HTML", "CSS", "Tailwind CSS", "Sass", "Figma", "Agile", "Scrum", "Jira", "OAuth", "JWT"
    ];

    private static readonly IReadOnlyDictionary<string, string> SectionAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["summary"] = "summary",
            ["professional summary"] = "summary",
            ["executive summary"] = "summary",
            ["profile"] = "summary",
            ["about"] = "summary",
            ["about me"] = "summary",
            ["objective"] = "summary",
            ["career objective"] = "summary",
            ["skills"] = "skills",
            ["technical skills"] = "skills",
            ["core skills"] = "skills",
            ["core competencies"] = "skills",
            ["competencies"] = "skills",
            ["technologies"] = "skills",
            ["tech stack"] = "skills",
            ["experience"] = "experience",
            ["work experience"] = "experience",
            ["professional experience"] = "experience",
            ["employment history"] = "experience",
            ["work history"] = "experience",
            ["career history"] = "experience",
            ["education"] = "education",
            ["academic background"] = "education",
            ["qualifications"] = "education",
            ["projects"] = "projects",
            ["key projects"] = "projects",
            ["selected projects"] = "projects",
            ["personal projects"] = "projects",
            ["achievements"] = "achievements",
            ["awards"] = "achievements",
            ["honors"] = "achievements",
            ["accomplishments"] = "achievements",
            ["certifications"] = "certifications",
            ["licenses"] = "certifications",
            ["licenses & certifications"] = "certifications",
            ["licenses and certifications"] = "certifications",
            ["certificates"] = "certifications"
        };

    private static readonly string[] KnownLocations =
    [
        "Remote", "Hybrid", "San Francisco", "New York", "Seattle", "Austin", "Boston", "Chicago",
        "Los Angeles", "Denver", "Atlanta", "Toronto", "Vancouver", "London", "Manchester",
        "Berlin", "Munich", "Amsterdam", "Dublin", "Singapore", "Bengaluru", "Bangalore",
        "Hyderabad", "Pune", "Mumbai", "Chennai", "Delhi", "Gurugram", "Noida", "Sydney", "Melbourne"
    ];

    [GeneratedRegex(@"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+\d{1,3}[\s.-]?)?(?:\(\d{2,4}\)[\s.-]?|\d{3,4}[\s.-])\d{3,4}[\s.-]?\d{3,5}(?!\d)")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"^(\d{4})\s*[-–—]\s*(\d{4})$")]
    private static partial Regex YearRangeRegex();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\+?\s*(?:years?|yrs?)\b(?:\s+of)?(?:\s+(?:professional|software|engineering|industry|relevant|hands-on))?\s*(?:experience|exp)?", RegexOptions.IgnoreCase)]
    private static partial Regex YearsExperienceRegex();

    [GeneratedRegex(@"(?:(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\.?\s+\d{4}|(?:19|20)\d{2})\s*(?:[-–—]|to)\s*(?:Present|Current|Now|(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\.?\s+\d{4}|(?:19|20)\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex EmploymentDateRangeRegex();

    [GeneratedRegex(@"\b(?:19|20)\d{2}\b")]
    private static partial Regex FourDigitYearRegex();

    [GeneratedRegex(@"(?:^|[\s,;/|•·(])(?:Go|Golang)(?=$|[\s,;/|•·):])")]
    private static partial Regex GoTokenContextRegex();

    [GeneratedRegex(@"(?:^|[,/|•·(]\s*)Go(?=\s*[,/|•·)])")]
    private static partial Regex GoStrictDelimitedRegex();

    [GeneratedRegex(@"(?:^|[\s,;/|•·(])Golang(?=$|[\s,;/|•·):])", RegexOptions.IgnoreCase)]
    private static partial Regex GolangRegex();

    [GeneratedRegex(@"(?:^|[,/|•·(]\s*)C(?=\s*[,/|•·)])")]
    private static partial Regex CStrictDelimitedRegex();

    [GeneratedRegex(@"(?:^|[,/|•·(]\s*)R(?=\s*[,/|•·)])")]
    private static partial Regex RStrictDelimitedRegex();

    public async Task<ResumeParseResult> ParseAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ResumeParseResult(
                "", "", "", "", "", 0, [], [], "[]", "[]",
                "Resume text was empty.",
                "[]", "[]", "[]", [],
                ["fullName", "email", "phone", "headline", "summary", "yearsExperience", "skills", "employmentHistory", "education"],
                "Fallback");
        }

        if (gemini.IsConfigured)
        {
            try
            {
                return await ParseWithGeminiAsync(text, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is GeminiApiException or JsonException)
            {
                var safeReason = ex is GeminiApiException gex ? gex.Category.ToString() : "InvalidJson";
                logger?.LogWarning("Gemini resume extraction failed ({Reason}); falling back to deterministic parser.", safeReason);
                return ParseDeterministic(
                    text,
                    $"AI resume extraction was unavailable ({safeReason}); deterministic extraction was used. Review all fields before saving.");
            }
        }

        return ParseDeterministic(
            text,
            "Gemini API key is not configured; deterministic resume extraction was used. Review all fields before saving.");
    }

    private async Task<ResumeParseResult> ParseWithGeminiAsync(string text, CancellationToken ct)
    {
        var boundedText = text.Length <= MaxResumePromptChars ? text : text[..MaxResumePromptChars];
        var prompt = $"""
            Extract structured candidate profile fields strictly from the resume text below.
            Do not infer or invent any skills, employers, dates, years of experience, locations, or degrees not explicitly stated.
            List any important missing or ambiguous fields in `missingOrUncertainFields`.

            Resume Text:
            {boundedText}
            """;

        const string systemInstruction =
            "You are a precise resume extraction engine. Extract only explicitly stated facts into the requested JSON schema.";

        using var doc = await ai.InvokeStructuredWorkflowAsync(
            "ResumeExtraction",
            prompt,
            systemInstruction,
            AiPromptsAndSchemas.ResumeExtractionSchema,
            "low",
            ct);

        var root = doc.RootElement;
        var missingOrUncertain = ValidationHelpers.NormalizeStringList(ReadStringList(root, "missingOrUncertainFields"), 30, 80);

        var fullName = ValidationHelpers.SanitizeBounded(ReadString(root, "fullName"), 200);
        var email = ValidationHelpers.SanitizeBounded(ReadString(root, "email"), 254);
        if (!ValidationHelpers.IsValidOptionalEmail(email))
        {
            email = "";
            if (!missingOrUncertain.Contains("email", StringComparer.OrdinalIgnoreCase))
                missingOrUncertain.Add("email");
        }

        var phone = ValidationHelpers.SanitizeBounded(ReadString(root, "phone"), 50);
        var headline = ValidationHelpers.SanitizeBounded(ReadString(root, "headline"), 300);
        var summary = ValidationHelpers.SanitizeBounded(ReadString(root, "summary"), 4000);

        var years = ReadDouble(root, "yearsExperience");
        if (double.IsNaN(years) || double.IsInfinity(years) || years < 0)
            years = 0;
        years = Math.Round(Math.Clamp(years, 0, 80), 1);

        var skills = ValidationHelpers.NormalizeStringList(ReadStringList(root, "skills"), 150, 100);
        var locations = ValidationHelpers.NormalizeStringList(ReadStringList(root, "locations"), 50, 120);
        var preferredJobTitles = ValidationHelpers.NormalizeStringList(ReadStringList(root, "preferredJobTitles"), 30, 120);

        var employmentHistoryJson = ExtractArrayJson(root, "employmentHistory");
        var educationJson = ExtractArrayJson(root, "education");
        var projectsJson = ExtractArrayJson(root, "projects");
        var achievementsJson = JsonSerializer.Serialize(ValidationHelpers.NormalizeStringList(ReadStringList(root, "achievements"), 50, 300));
        var certificationsJson = JsonSerializer.Serialize(ValidationHelpers.NormalizeStringList(ReadStringList(root, "certifications"), 50, 200));

        return new ResumeParseResult(
            fullName,
            email,
            phone,
            headline,
            summary,
            years,
            skills,
            locations,
            employmentHistoryJson,
            educationJson,
            Warning: null,
            ProjectsJson: projectsJson,
            AchievementsJson: achievementsJson,
            CertificationsJson: certificationsJson,
            PreferredJobTitles: preferredJobTitles,
            MissingOrUncertainFields: missingOrUncertain,
            ParseSource: "Gemini");
    }

    public static ResumeParseResult ParseDeterministic(string text, string? warning = null)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var rawLines = normalized.Split('\n').Select(l => l.Trim()).ToList();
        var nonEmptyLines = rawLines.Where(l => !string.IsNullOrEmpty(l)).ToList();

        var email = ExtractEmail(normalized);
        var phone = ExtractPhone(normalized);
        var sections = SplitIntoSections(rawLines);

        var fullName = ExtractCandidateName(nonEmptyLines);
        var headline = ExtractHeadline(nonEmptyLines, fullName);

        var summary = sections.TryGetValue("summary", out var summaryLines) && summaryLines.Count > 0
            ? ValidationHelpers.SanitizeBounded(string.Join(" ", summaryLines), 4000)
            : ValidationHelpers.SanitizeBounded(string.Join(" ", nonEmptyLines.Take(12)), 1000);

        var yearsExperience = ExtractYearsExperience(normalized);
        var skills = ExtractSkills(normalized, sections.GetValueOrDefault("skills"));
        var locations = ExtractLocations(normalized);

        var employmentEntries = ParseEmploymentEntries(sections.GetValueOrDefault("experience"));
        var educationEntries = ParseEducationEntries(sections.GetValueOrDefault("education"));
        var projectEntries = ParseProjectEntries(sections.GetValueOrDefault("projects"));
        var achievements = ParseBulletStrings(sections.GetValueOrDefault("achievements"));
        var certifications = ParseBulletStrings(sections.GetValueOrDefault("certifications"));

        var employmentHistoryJson = JsonSerializer.Serialize(employmentEntries);
        var educationJson = JsonSerializer.Serialize(educationEntries);
        var projectsJson = JsonSerializer.Serialize(projectEntries);
        var achievementsJson = JsonSerializer.Serialize(achievements);
        var certificationsJson = JsonSerializer.Serialize(certifications);

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(fullName)) missing.Add("fullName");
        if (string.IsNullOrWhiteSpace(email)) missing.Add("email");
        if (string.IsNullOrWhiteSpace(phone)) missing.Add("phone");
        if (string.IsNullOrWhiteSpace(headline)) missing.Add("headline");
        if (string.IsNullOrWhiteSpace(summary)) missing.Add("summary");
        if (yearsExperience <= 0) missing.Add("yearsExperience");
        if (skills.Count == 0) missing.Add("skills");
        if (employmentEntries.Count == 0) missing.Add("employmentHistory");
        if (educationEntries.Count == 0) missing.Add("education");

        return new ResumeParseResult(
            fullName,
            email,
            phone,
            headline,
            summary,
            yearsExperience,
            skills,
            locations,
            employmentHistoryJson,
            educationJson,
            warning,
            ProjectsJson: projectsJson,
            AchievementsJson: achievementsJson,
            CertificationsJson: certificationsJson,
            PreferredJobTitles: [],
            MissingOrUncertainFields: missing,
            ParseSource: "Fallback");
    }

    private static string ExtractEmail(string text)
    {
        var match = EmailRegex().Match(text);
        if (!match.Success) return "";
        var email = match.Value.Trim();
        return ValidationHelpers.IsValidOptionalEmail(email) ? ValidationHelpers.SanitizeBounded(email, 254) : "";
    }

    private static string ExtractPhone(string text)
    {
        foreach (Match match in PhoneRegex().Matches(text))
        {
            var candidate = match.Value.Trim();
            if (YearRangeRegex().IsMatch(candidate))
                continue;

            var digitCount = candidate.Count(char.IsDigit);
            if (digitCount is >= 10 and <= 15 || (candidate.StartsWith('+') && digitCount is >= 8 and <= 15))
                return ValidationHelpers.SanitizeBounded(candidate, 50);
        }
        return "";
    }

    private static Dictionary<string, List<string>> SplitIntoSections(List<string> rawLines)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? currentSection = null;

        foreach (var line in rawLines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var normalizedHeading = line.Trim().Trim('#', '*', '-', '•', ':', ' ').Trim();
            if (normalizedHeading.Length is > 0 and <= 50 && SectionAliases.TryGetValue(normalizedHeading, out var mappedSection))
            {
                currentSection = mappedSection;
                if (!sections.ContainsKey(currentSection))
                    sections[currentSection] = [];
                continue;
            }

            if (currentSection is not null)
                sections[currentSection].Add(line);
        }

        return sections;
    }

    private static string ExtractCandidateName(List<string> nonEmptyLines)
    {
        foreach (var line in nonEmptyLines.Take(8))
        {
            var primarySegment = line.Split(['|', '•'], StringSplitOptions.TrimEntries)[0];
            if (string.IsNullOrWhiteSpace(primarySegment) || primarySegment.Length > 60)
                continue;

            var lower = primarySegment.ToLowerInvariant();
            if (lower.Contains('@') ||
                lower.Contains("http") ||
                lower.Contains("linkedin.com") ||
                lower.Contains("github.com") ||
                lower is "resume" or "curriculum vitae" or "cv" ||
                SectionAliases.ContainsKey(primarySegment.TrimEnd(':')))
            {
                continue;
            }

            if (primarySegment.Any(char.IsDigit))
                continue;

            var words = primarySegment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length is >= 2 and <= 4 &&
                words.All(w => w.All(c => char.IsLetter(c) || c is '-' or '\'' or '.')))
            {
                return ValidationHelpers.SanitizeBounded(primarySegment, 200);
            }
        }

        return "";
    }

    private static string ExtractHeadline(List<string> nonEmptyLines, string fullName)
    {
        foreach (var line in nonEmptyLines.Take(10))
        {
            if (!string.IsNullOrWhiteSpace(fullName) && line.Equals(fullName, StringComparison.OrdinalIgnoreCase))
                continue;

            var candidate = line.Split(['|', '•'], StringSplitOptions.TrimEntries)[0];
            if (string.IsNullOrWhiteSpace(candidate) || candidate.Length is < 4 or > 120)
                continue;

            if (candidate.Contains('@') ||
                candidate.Contains("http", StringComparison.OrdinalIgnoreCase) ||
                candidate.Any(char.IsDigit) ||
                SectionAliases.ContainsKey(candidate.TrimEnd(':')))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(fullName) && candidate.StartsWith(fullName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (KnownLocations.Any(loc => candidate.Equals(loc, StringComparison.OrdinalIgnoreCase)))
                continue;

            return ValidationHelpers.SanitizeBounded(candidate, 300);
        }

        return "";
    }

    private static double ExtractYearsExperience(string text)
    {
        double maxYears = 0;
        foreach (Match match in YearsExperienceRegex().Matches(text))
        {
            if (double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) &&
                parsed is > 0 and <= 60)
            {
                if (parsed > maxYears)
                    maxYears = parsed;
            }
        }

        return Math.Round(maxYears, 1);
    }

    private static List<string> ExtractSkills(string fullText, List<string>? skillsSectionLines)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var skill in StandardSkillCatalog)
        {
            var pattern = $@"(?:^|[\s,;/|•·():-]){Regex.Escape(skill)}(?=$|[\s,;/|•·():,.])";
            if (Regex.IsMatch(fullText, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline))
                found.Add(skill);
        }

        // Strict handling for short ambiguous language names so normal English words like "go" or middle initials never match.
        if (GolangRegex().IsMatch(fullText) ||
            GoStrictDelimitedRegex().IsMatch(fullText) ||
            (skillsSectionLines is not null && skillsSectionLines.Any(line => GoTokenContextRegex().IsMatch(line))))
        {
            found.Add("Go");
        }

        if (CStrictDelimitedRegex().IsMatch(fullText) ||
            (skillsSectionLines is not null && skillsSectionLines.Any(line => CStrictDelimitedRegex().IsMatch(line))))
        {
            found.Add("C");
        }

        if (RStrictDelimitedRegex().IsMatch(fullText) ||
            (skillsSectionLines is not null && skillsSectionLines.Any(line => RStrictDelimitedRegex().IsMatch(line))))
        {
            found.Add("R");
        }

        if (skillsSectionLines is not null)
        {
            foreach (var rawLine in skillsSectionLines)
            {
                var content = rawLine;
                var colonIdx = content.IndexOf(':');
                if (colonIdx > 0 && colonIdx < 35)
                    content = content[(colonIdx + 1)..];

                var tokens = content.Split([',', '|', '•', '·', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                foreach (var token in tokens)
                {
                    var cleaned = token.Trim('-', '*', ' ');
                    if (cleaned.Length is >= 2 and <= 40 &&
                        !cleaned.Contains("http", StringComparison.OrdinalIgnoreCase) &&
                        cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 4)
                    {
                        found.Add(cleaned);
                    }
                }
            }
        }

        return ValidationHelpers.NormalizeStringList(found, maxItems: 150, maxItemLength: 100);
    }

    private static List<string> ExtractLocations(string text)
    {
        var locations = new List<string>();
        foreach (var loc in KnownLocations)
        {
            var pattern = $@"(?:^|[\s,;|•·(]){Regex.Escape(loc)}(?=$|[\s,;|•·)])";
            if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline))
                locations.Add(loc);
        }

        return ValidationHelpers.NormalizeStringList(locations, maxItems: 20, maxItemLength: 120);
    }

    private static List<object> ParseEmploymentEntries(List<string>? lines)
    {
        if (lines is null || lines.Count == 0)
            return [];

        var entries = new List<object>();
        string currentTitle = "";
        string currentCompany = "";
        string currentStart = "";
        string currentEnd = "";
        var currentBullets = new List<string>();

        void FlushEntry()
        {
            if (string.IsNullOrWhiteSpace(currentTitle) &&
                string.IsNullOrWhiteSpace(currentCompany) &&
                currentBullets.Count == 0)
            {
                return;
            }

            entries.Add(new
            {
                company = currentCompany,
                title = currentTitle,
                location = "",
                startDate = currentStart,
                endDate = currentEnd,
                responsibilities = currentBullets.ToList(),
                achievements = Array.Empty<string>()
            });

            currentTitle = "";
            currentCompany = "";
            currentStart = "";
            currentEnd = "";
            currentBullets.Clear();
        }

        foreach (var line in lines)
        {
            var isBullet = line.StartsWith('-') || line.StartsWith('•') || line.StartsWith('*') || line.StartsWith('·');
            if (isBullet)
            {
                var bulletText = line.TrimStart('-', '•', '*', '·', ' ');
                if (!string.IsNullOrWhiteSpace(bulletText))
                    currentBullets.Add(ValidationHelpers.SanitizeBounded(bulletText, 500));
                continue;
            }

            var dateMatch = EmploymentDateRangeRegex().Match(line);
            if (dateMatch.Success)
            {
                FlushEntry();

                var dateSpan = dateMatch.Value.Trim();
                var dateParts = dateSpan.Split([" - ", " – ", " — ", " to ", "-", "–", "—"], 2, StringSplitOptions.TrimEntries);
                currentStart = dateParts.Length > 0 ? dateParts[0] : "";
                currentEnd = dateParts.Length > 1 ? dateParts[1] : "";

                var headerWithoutDate = line.Replace(dateMatch.Value, "", StringComparison.Ordinal).Trim(' ', '|', ',', '-', '–', '—');
                SplitTitleAndCompany(headerWithoutDate, out currentTitle, out currentCompany);
                continue;
            }

            if (string.IsNullOrWhiteSpace(currentTitle) && string.IsNullOrWhiteSpace(currentCompany))
            {
                SplitTitleAndCompany(line, out currentTitle, out currentCompany);
            }
            else if (string.IsNullOrWhiteSpace(currentCompany) && line.Length <= 80)
            {
                currentCompany = ValidationHelpers.SanitizeBounded(line, 150);
            }
            else
            {
                currentBullets.Add(ValidationHelpers.SanitizeBounded(line, 500));
            }
        }

        FlushEntry();
        return entries;
    }

    private static void SplitTitleAndCompany(string header, out string title, out string company)
    {
        title = "";
        company = "";
        if (string.IsNullOrWhiteSpace(header))
            return;

        if (header.Contains(" at ", StringComparison.OrdinalIgnoreCase))
        {
            var idx = header.IndexOf(" at ", StringComparison.OrdinalIgnoreCase);
            title = ValidationHelpers.SanitizeBounded(header[..idx], 150);
            company = ValidationHelpers.SanitizeBounded(header[(idx + 4)..], 150);
            return;
        }

        var parts = header.Split(['|', ',', '—', '–'], 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2)
        {
            title = ValidationHelpers.SanitizeBounded(parts[0], 150);
            company = ValidationHelpers.SanitizeBounded(parts[1], 150);
        }
        else
        {
            title = ValidationHelpers.SanitizeBounded(header, 150);
        }
    }

    private static List<object> ParseEducationEntries(List<string>? lines)
    {
        if (lines is null || lines.Count == 0)
            return [];

        var entries = new List<object>();
        foreach (var line in lines)
        {
            var clean = line.TrimStart('-', '•', '*', '·', ' ');
            if (string.IsNullOrWhiteSpace(clean))
                continue;

            var years = FourDigitYearRegex().Matches(clean).Select(m => m.Value).ToList();
            var startYear = years.Count >= 2 ? years[0] : "";
            var endYear = years.Count >= 1 ? years[^1] : "";

            var parts = clean.Split(['|', ',', '—', '–', '-'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var degree = parts.Length > 0 ? ValidationHelpers.SanitizeBounded(parts[0], 150) : clean;
            var institution = parts.Length > 1 ? ValidationHelpers.SanitizeBounded(parts[1], 150) : "";

            entries.Add(new
            {
                institution,
                degree,
                fieldOfStudy = "",
                startYear,
                endYear
            });
        }

        return entries;
    }

    private static List<object> ParseProjectEntries(List<string>? lines)
    {
        if (lines is null || lines.Count == 0)
            return [];

        var entries = new List<object>();
        foreach (var line in lines)
        {
            var clean = line.TrimStart('-', '•', '*', '·', ' ');
            if (string.IsNullOrWhiteSpace(clean))
                continue;

            var parts = clean.Split([':', '-', '—'], 2, StringSplitOptions.TrimEntries);
            var name = parts.Length > 0 ? ValidationHelpers.SanitizeBounded(parts[0], 120) : "Project";
            var description = parts.Length > 1 ? ValidationHelpers.SanitizeBounded(parts[1], 500) : ValidationHelpers.SanitizeBounded(clean, 500);
            var techs = ExtractSkills(clean, null);

            entries.Add(new
            {
                name,
                description,
                technologies = techs
            });
        }

        return entries;
    }

    private static List<string> ParseBulletStrings(List<string>? lines)
    {
        if (lines is null || lines.Count == 0)
            return [];

        return lines
            .Select(l => l.TrimStart('-', '•', '*', '·', ' ').Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => ValidationHelpers.SanitizeBounded(l, 300))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(50)
            .ToList();
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? ""
            : "";

    private static double ReadDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop))
            return 0;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
            return d;
        if (prop.ValueKind == JsonValueKind.String && double.TryParse(prop.GetString(), out var parsed))
            return parsed;
        return 0;
    }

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

    private static string ExtractArrayJson(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
            return "[]";

        var raw = prop.GetRawText();
        return raw.Length <= 250_000 ? raw : "[]";
    }
}
