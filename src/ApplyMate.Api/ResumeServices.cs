using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;

namespace ApplyMate.Api;

public interface IResumeProfileParser
{
    Task<ResumeParseResult> ParseAsync(string text, CancellationToken cancellationToken);
}

public sealed class ResumeProfileParser(GeminiApiClient gemini) : IResumeProfileParser
{
    private static readonly string[] KnownSkills =
    [
        "C#", ".NET", ".NET Core", "ASP.NET Core", "Minimal APIs", "Microservices", "Clean Architecture",
        "CQRS", "Entity Framework Core", "EF Core", "Dapper", "SQL Server", "PostgreSQL", "MySQL",
        "Redis", "RabbitMQ", "Azure", "AWS", "Docker", "Kubernetes", "Terraform", "GitHub Actions",
        "GitLab CI", "CI/CD", "OpenTelemetry", "Prometheus", "Grafana", "Jaeger", "Elasticsearch",
        "Kibana", "React", "TypeScript", "JavaScript", "Python", "REST APIs", "gRPC", "xUnit", "NUnit"
    ];

    public async Task<ResumeParseResult> ParseAsync(string text, CancellationToken cancellationToken)
    {
        if (!gemini.IsConfigured)
            return Fallback(text, "GEMINI_API_KEY is not configured; basic extraction was used.");

        try
        {
            var json = await gemini.GenerateTextAsync(
                text[..Math.Min(text.Length, 22000)],
                "Extract a candidate profile from the supplied resume. Return JSON only with properties fullName,email,phone,headline,summary,yearsExperience,skills (string array),locations (string array),employmentHistory (array),education (array). Never invent facts. Use empty strings, arrays or 0 when data is absent. Do not infer protected characteristics.",
                jsonMode: true,
                cancellationToken);
            using var result = JsonDocument.Parse(json);
            var root = result.RootElement;
            return new ResumeParseResult(
                ReadString(root, "fullName"), ReadString(root, "email"), ReadString(root, "phone"),
                ReadString(root, "headline"), ReadString(root, "summary"), ReadDouble(root, "yearsExperience"),
                ReadStringList(root, "skills"), ReadStringList(root, "locations"),
                ReadRawArray(root, "employmentHistory"), ReadRawArray(root, "education"), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return Fallback(text, "Gemini parsing was unavailable; basic extraction was used. Review all fields.");
        }
    }

    private static ResumeParseResult Fallback(string text, string warning)
    {
        var email = Regex.Match(text, @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase).Value;
        var phone = Regex.Match(text, @"(?:\+?\d[\d\s().-]{7,}\d)").Value;
        var skills = KnownSkills.Where(s => text.Contains(s, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var firstLine = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return new ResumeParseResult(firstLine.Length <= 100 ? firstLine : "", email, phone,
            "", text[..Math.Min(text.Length, 1200)], 0, skills, [], "[]", "[]", warning);
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
    private static double ReadDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var p) && p.TryGetDouble(out var value) ? value : 0;
    private static List<string> ReadStringList(JsonElement root, string name) =>
        root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
    private static string ReadRawArray(JsonElement root, string name) =>
        root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Array ? p.GetRawText() : "[]";
}

public static class ResumeTextExtractor
{
    public static string Extract(string path, string extension)
    {
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            using var pdf = PdfDocument.Open(path);
            return string.Join(Environment.NewLine, pdf.GetPages().Select(p => p.Text));
        }
        if (extension.Equals(".docx", StringComparison.OrdinalIgnoreCase))
        {
            using var document = WordprocessingDocument.Open(path, false);
            return document.MainDocumentPart?.Document?.Body?.InnerText ?? "";
        }
        throw new InvalidOperationException("Only PDF and DOCX files are supported.");
    }
}
