using System.Globalization;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using PdfPageSize = UglyToad.PdfPig.Content.PageSize;
using Wp = DocumentFormat.OpenXml.Wordprocessing;

namespace ApplyMate.Api;

/// <summary>
/// Exports tailored resumes into ATS-friendly single-column DOCX and PDF documents.
/// </summary>
public sealed class ResumeDocumentExporter
{
    public byte[] ExportDocx(TailoredResume tailored, CandidateProfile profile)
    {
        ArgumentNullException.ThrowIfNull(tailored);
        ArgumentNullException.ThrowIfNull(profile);

        var model = BuildExportModel(tailored, profile);

        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var mainPart = doc.AddMainDocumentPart();
            mainPart.Document = new Wp.Document();
            var body = mainPart.Document.AppendChild(new Wp.Body());

            if (model.UseMarkdownLines)
            {
                WriteMarkdownDocx(body, model.MarkdownLines);
            }
            else
            {
                WriteStructuredDocx(body, model);
            }

            body.AppendChild(new Wp.SectionProperties(
                new Wp.PageSize { Width = 12240U, Height = 15840U },
                new Wp.PageMargin { Top = 1080, Right = 1080U, Bottom = 1080, Left = 1080U }));

            mainPart.Document.Save();
        }

        return stream.ToArray();
    }

    public byte[] ExportPdf(TailoredResume tailored, CandidateProfile profile)
    {
        ArgumentNullException.ThrowIfNull(tailored);
        ArgumentNullException.ThrowIfNull(profile);

        var model = BuildExportModel(tailored, profile);

        using var builder = new PdfDocumentBuilder();
        var regularFont = builder.AddStandard14Font(Standard14Font.Helvetica);
        var boldFont = builder.AddStandard14Font(Standard14Font.HelveticaBold);

        var writer = new PdfLayoutWriter(builder, regularFont, boldFont);

        if (model.UseMarkdownLines)
        {
            WriteMarkdownPdf(writer, model.MarkdownLines);
        }
        else
        {
            WriteStructuredPdf(writer, model);
        }

        return builder.Build();
    }

    private static void WriteStructuredDocx(Wp.Body body, ExportResumeModel model)
    {
        body.AppendChild(CreateParagraph(model.FullName, fontSizeHalfPoints: "32", bold: true, after: "40", colorHex: "111827"));

        if (!string.IsNullOrWhiteSpace(model.Headline))
            body.AppendChild(CreateParagraph(model.Headline, fontSizeHalfPoints: "22", bold: false, after: "40", colorHex: "374151"));

        if (!string.IsNullOrWhiteSpace(model.ContactLine))
            body.AppendChild(CreateParagraph(model.ContactLine, fontSizeHalfPoints: "19", bold: false, after: "140", colorHex: "4B5563"));

        if (!string.IsNullOrWhiteSpace(model.Summary))
        {
            body.AppendChild(CreateSectionHeading("PROFESSIONAL SUMMARY"));
            body.AppendChild(CreateParagraph(model.Summary, fontSizeHalfPoints: "20", bold: false, after: "100"));
        }

        if (model.Skills.Count > 0)
        {
            body.AppendChild(CreateSectionHeading("CORE SKILLS"));
            body.AppendChild(CreateParagraph(string.Join(", ", model.Skills), fontSizeHalfPoints: "20", bold: false, after: "100"));
        }

        if (model.Experience.Count > 0)
        {
            body.AppendChild(CreateSectionHeading("EXPERIENCE"));
            foreach (var exp in model.Experience)
            {
                var headerParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(exp.Title)) headerParts.Add(exp.Title);
                if (!string.IsNullOrWhiteSpace(exp.Company)) headerParts.Add(exp.Company);
                var titleLine = string.Join(" - ", headerParts);
                if (!string.IsNullOrWhiteSpace(exp.Period))
                    titleLine = string.IsNullOrWhiteSpace(titleLine) ? exp.Period : $"{titleLine} | {exp.Period}";

                if (!string.IsNullOrWhiteSpace(titleLine))
                    body.AppendChild(CreateParagraph(titleLine, fontSizeHalfPoints: "21", bold: true, before: "60", after: "30"));

                foreach (var bullet in exp.Bullets)
                    body.AppendChild(CreateBulletParagraph(bullet));
            }
        }

        if (model.Projects.Count > 0)
        {
            body.AppendChild(CreateSectionHeading("PROJECTS"));
            foreach (var project in model.Projects)
                body.AppendChild(CreateBulletParagraph(project));
        }

        if (model.Education.Count > 0)
        {
            body.AppendChild(CreateSectionHeading("EDUCATION"));
            foreach (var edu in model.Education)
                body.AppendChild(CreateParagraph(edu, fontSizeHalfPoints: "20", bold: false, after: "60"));
        }

        if (model.Certifications.Count > 0)
        {
            body.AppendChild(CreateSectionHeading("CERTIFICATIONS"));
            foreach (var cert in model.Certifications)
                body.AppendChild(CreateBulletParagraph(cert));
        }

        if (model.Achievements.Count > 0)
        {
            body.AppendChild(CreateSectionHeading("ACHIEVEMENTS"));
            foreach (var achievement in model.Achievements)
                body.AppendChild(CreateBulletParagraph(achievement));
        }
    }

    private static void WriteMarkdownDocx(Wp.Body body, IReadOnlyList<string> lines)
    {
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
                continue;

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                body.AppendChild(CreateParagraph(line[2..].Trim(), fontSizeHalfPoints: "32", bold: true, after: "60", colorHex: "111827"));
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                body.AppendChild(CreateSectionHeading(line[3..].Trim().ToUpperInvariant()));
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                body.AppendChild(CreateParagraph(line[4..].Trim(), fontSizeHalfPoints: "21", bold: true, before: "60", after: "30"));
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                body.AppendChild(CreateBulletParagraph(line[2..].Trim()));
            }
            else
            {
                body.AppendChild(CreateParagraph(line, fontSizeHalfPoints: "20", bold: false, after: "60"));
            }
        }
    }

    private static void WriteStructuredPdf(PdfLayoutWriter writer, ExportResumeModel model)
    {
        writer.WriteWrapped(model.FullName, fontSize: 16, bold: true, extraBottomGap: 4);

        if (!string.IsNullOrWhiteSpace(model.Headline))
            writer.WriteWrapped(model.Headline, fontSize: 11, bold: false, extraBottomGap: 3);

        if (!string.IsNullOrWhiteSpace(model.ContactLine))
            writer.WriteWrapped(model.ContactLine, fontSize: 9.5, bold: false, extraBottomGap: 8);

        if (!string.IsNullOrWhiteSpace(model.Summary))
        {
            writer.WriteSectionHeader("PROFESSIONAL SUMMARY");
            writer.WriteWrapped(model.Summary, fontSize: 10, bold: false, extraBottomGap: 6);
        }

        if (model.Skills.Count > 0)
        {
            writer.WriteSectionHeader("CORE SKILLS");
            writer.WriteWrapped(string.Join(", ", model.Skills), fontSize: 10, bold: false, extraBottomGap: 6);
        }

        if (model.Experience.Count > 0)
        {
            writer.WriteSectionHeader("EXPERIENCE");
            foreach (var exp in model.Experience)
            {
                var headerParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(exp.Title)) headerParts.Add(exp.Title);
                if (!string.IsNullOrWhiteSpace(exp.Company)) headerParts.Add(exp.Company);
                var titleLine = string.Join(" - ", headerParts);
                if (!string.IsNullOrWhiteSpace(exp.Period))
                    titleLine = string.IsNullOrWhiteSpace(titleLine) ? exp.Period : $"{titleLine} | {exp.Period}";

                if (!string.IsNullOrWhiteSpace(titleLine))
                    writer.WriteWrapped(titleLine, fontSize: 10.5, bold: true, extraBottomGap: 2);

                foreach (var bullet in exp.Bullets)
                    writer.WriteWrapped($"- {bullet}", fontSize: 10, bold: false, indent: 12, extraBottomGap: 2);

                writer.AddSpace(4);
            }
        }

        if (model.Projects.Count > 0)
        {
            writer.WriteSectionHeader("PROJECTS");
            foreach (var project in model.Projects)
                writer.WriteWrapped($"- {project}", fontSize: 10, bold: false, indent: 12, extraBottomGap: 2);
            writer.AddSpace(4);
        }

        if (model.Education.Count > 0)
        {
            writer.WriteSectionHeader("EDUCATION");
            foreach (var edu in model.Education)
                writer.WriteWrapped(edu, fontSize: 10, bold: false, extraBottomGap: 3);
        }

        if (model.Certifications.Count > 0)
        {
            writer.WriteSectionHeader("CERTIFICATIONS");
            foreach (var cert in model.Certifications)
                writer.WriteWrapped($"- {cert}", fontSize: 10, bold: false, indent: 12, extraBottomGap: 2);
        }

        if (model.Achievements.Count > 0)
        {
            writer.WriteSectionHeader("ACHIEVEMENTS");
            foreach (var achievement in model.Achievements)
                writer.WriteWrapped($"- {achievement}", fontSize: 10, bold: false, indent: 12, extraBottomGap: 2);
        }
    }

    private static void WriteMarkdownPdf(PdfLayoutWriter writer, IReadOnlyList<string> lines)
    {
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
            {
                writer.AddSpace(4);
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                writer.WriteWrapped(line[2..].Trim(), fontSize: 16, bold: true, extraBottomGap: 4);
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                writer.WriteSectionHeader(line[3..].Trim().ToUpperInvariant());
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                writer.WriteWrapped(line[4..].Trim(), fontSize: 10.5, bold: true, extraBottomGap: 2);
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                writer.WriteWrapped($"- {line[2..].Trim()}", fontSize: 10, bold: false, indent: 12, extraBottomGap: 2);
            }
            else
            {
                writer.WriteWrapped(line, fontSize: 10, bold: false, extraBottomGap: 3);
            }
        }
    }

    private static Wp.Paragraph CreateSectionHeading(string title)
    {
        var pPr = new Wp.ParagraphProperties(
            new Wp.ParagraphBorders(
                new Wp.BottomBorder { Val = Wp.BorderValues.Single, Size = 6U, Space = 4U, Color = "CBD5E1" }),
            new Wp.SpacingBetweenLines { Before = "160", After = "60" });

        var rPr = new Wp.RunProperties(
            new Wp.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" },
            new Wp.Bold(),
            new Wp.Color { Val = "1E293B" },
            new Wp.FontSize { Val = "22" });

        return new Wp.Paragraph(
            pPr,
            new Wp.Run(rPr, new Wp.Text(title) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static Wp.Paragraph CreateParagraph(
        string text,
        string fontSizeHalfPoints,
        bool bold,
        string before = "0",
        string after = "60",
        string colorHex = "111827")
    {
        var pPr = new Wp.ParagraphProperties(
            new Wp.SpacingBetweenLines { Before = before, After = after, Line = "260" });

        var rPr = new Wp.RunProperties(
            new Wp.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" });
        if (bold)
            rPr.AppendChild(new Wp.Bold());
        rPr.AppendChild(new Wp.Color { Val = colorHex });
        rPr.AppendChild(new Wp.FontSize { Val = fontSizeHalfPoints });

        return new Wp.Paragraph(
            pPr,
            new Wp.Run(rPr, new Wp.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static Wp.Paragraph CreateBulletParagraph(string text)
    {
        var pPr = new Wp.ParagraphProperties(
            new Wp.SpacingBetweenLines { Before = "0", After = "40", Line = "250" },
            new Wp.Indentation { Left = "360", Hanging = "180" });

        var rPr = new Wp.RunProperties(
            new Wp.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" },
            new Wp.Color { Val = "111827" },
            new Wp.FontSize { Val = "20" });

        return new Wp.Paragraph(
            pPr,
            new Wp.Run(rPr, new Wp.Text($"- {text}") { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static ExportResumeModel BuildExportModel(TailoredResume tailored, CandidateProfile profile)
    {
        var fullName = string.IsNullOrWhiteSpace(profile.FullName) ? "Candidate Resume" : profile.FullName.Trim();
        var contactParts = new[]
            {
                profile.Email,
                profile.Phone,
                profile.Locations.FirstOrDefault(),
                profile.LinkedInUrl,
                profile.GitHubUrl,
                profile.PortfolioUrl
            }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToList();
        var contactLine = string.Join(" | ", contactParts);

        var hasStructuredContent = TryParseTailoredContent(tailored.ContentJson, out var content);

        if (!hasStructuredContent && !string.IsNullOrWhiteSpace(tailored.RenderedMarkdown))
        {
            return new ExportResumeModel(
                fullName, "", contactLine, "", [], [], [], [], [], [],
                UseMarkdownLines: true,
                MarkdownLines: tailored.RenderedMarkdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'));
        }

        if (hasStructuredContent && !string.IsNullOrWhiteSpace(tailored.RenderedMarkdown))
        {
            var expectedMarkdown = RenderMarkdownFromStructured(content!, profile);
            if (!NormalizeMarkdownForCompare(tailored.RenderedMarkdown)
                .Equals(NormalizeMarkdownForCompare(expectedMarkdown), StringComparison.Ordinal))
            {
                return new ExportResumeModel(
                    fullName, "", contactLine, "", [], [], [], [], [], [],
                    UseMarkdownLines: true,
                    MarkdownLines: tailored.RenderedMarkdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'));
            }
        }

        var headline = !string.IsNullOrWhiteSpace(content?.Headline) ? content!.Headline : profile.Headline;
        var summary = !string.IsNullOrWhiteSpace(content?.TailoredSummary) ? content!.TailoredSummary : profile.Summary;
        var skills = content?.PrioritizedSkills is { Count: > 0 } ? content.PrioritizedSkills : profile.Skills;
        var experience = content?.HighlightedExperience is { Count: > 0 }
            ? content.HighlightedExperience
            : ParseProfileEmployment(profile.EmploymentHistoryJson);
        var projects = content?.HighlightedProjects is { Count: > 0 }
            ? content.HighlightedProjects
            : ParseProfileProjects(profile.ProjectsJson);
        var education = ParseProfileEducation(profile.EducationJson);
        var certifications = ParseStringJsonArray(profile.CertificationsJson);
        var achievements = ParseStringJsonArray(profile.AchievementsJson);

        return new ExportResumeModel(
            fullName,
            headline,
            contactLine,
            summary,
            skills,
            experience,
            projects,
            education,
            certifications,
            achievements,
            UseMarkdownLines: false,
            MarkdownLines: []);
    }

    internal static string RenderMarkdownFromStructured(TailoredContentModel content, CandidateProfile profile)
    {
        var sb = new StringBuilder();
        var fullName = string.IsNullOrWhiteSpace(profile.FullName) ? "Candidate Resume" : profile.FullName.Trim();
        sb.AppendLine($"# {fullName}");

        var headline = !string.IsNullOrWhiteSpace(content.Headline) ? content.Headline : profile.Headline;
        if (!string.IsNullOrWhiteSpace(headline))
            sb.AppendLine(headline.Trim());

        var contactParts = new[]
            {
                profile.Email,
                profile.Phone,
                profile.Locations.FirstOrDefault(),
                profile.LinkedInUrl,
                profile.GitHubUrl,
                profile.PortfolioUrl
            }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToList();

        if (contactParts.Count > 0)
            sb.AppendLine(string.Join(" | ", contactParts));

        var summary = !string.IsNullOrWhiteSpace(content.TailoredSummary) ? content.TailoredSummary : profile.Summary;
        if (!string.IsNullOrWhiteSpace(summary))
        {
            sb.AppendLine();
            sb.AppendLine("## Professional Summary");
            sb.AppendLine(summary.Trim());
        }

        var skills = content.PrioritizedSkills.Count > 0 ? content.PrioritizedSkills : profile.Skills;
        if (skills.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Core Skills");
            sb.AppendLine(string.Join(", ", skills));
        }

        var experience = content.HighlightedExperience.Count > 0
            ? content.HighlightedExperience
            : ParseProfileEmployment(profile.EmploymentHistoryJson);
        if (experience.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Experience");
            foreach (var exp in experience)
            {
                var roleTitle = string.Join(" - ", new[] { exp.Title, exp.Company }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (!string.IsNullOrWhiteSpace(exp.Period))
                    roleTitle = string.IsNullOrWhiteSpace(roleTitle) ? exp.Period : $"{roleTitle} | {exp.Period}";

                if (!string.IsNullOrWhiteSpace(roleTitle))
                    sb.AppendLine($"### {roleTitle}");
                foreach (var bullet in exp.Bullets)
                    sb.AppendLine($"- {bullet}");
            }
        }

        var projects = content.HighlightedProjects.Count > 0
            ? content.HighlightedProjects
            : ParseProfileProjects(profile.ProjectsJson);
        if (projects.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Projects");
            foreach (var project in projects)
                sb.AppendLine($"- {project}");
        }

        var education = ParseProfileEducation(profile.EducationJson);
        if (education.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Education");
            foreach (var edu in education)
                sb.AppendLine($"- {edu}");
        }

        var certifications = ParseStringJsonArray(profile.CertificationsJson);
        if (certifications.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Certifications");
            foreach (var cert in certifications)
                sb.AppendLine($"- {cert}");
        }

        var achievements = ParseStringJsonArray(profile.AchievementsJson);
        if (achievements.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Achievements");
            foreach (var achievement in achievements)
                sb.AppendLine($"- {achievement}");
        }

        return sb.ToString().Trim();
    }

    private static string NormalizeMarkdownForCompare(string markdown) =>
        markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static bool TryParseTailoredContent(string? contentJson, out TailoredContentModel? model)
    {
        model = null;
        if (string.IsNullOrWhiteSpace(contentJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            var root = doc.RootElement;
            var headline = ReadString(root, "headline");
            var summary = ReadString(root, "tailoredSummary");
            var skills = ReadStringList(root, "prioritizedSkills");
            var projects = ReadStringList(root, "highlightedProjects");
            var expList = new List<ExportExperienceItem>();

            if (root.TryGetProperty("highlightedExperience", out var expProp) && expProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in expProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    expList.Add(new ExportExperienceItem(
                        ReadString(item, "company"),
                        ReadString(item, "title"),
                        ReadString(item, "period"),
                        ReadStringList(item, "bullets")));
                }
            }

            if (string.IsNullOrWhiteSpace(headline) &&
                string.IsNullOrWhiteSpace(summary) &&
                skills.Count == 0 &&
                expList.Count == 0 &&
                projects.Count == 0)
            {
                return false;
            }

            model = new TailoredContentModel(headline, summary, skills, expList, projects);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static List<ExportExperienceItem> ParseProfileEmployment(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

            var list = new List<ExportExperienceItem>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var start = ReadString(item, "startDate");
                var end = ReadString(item, "endDate");
                var period = !string.IsNullOrWhiteSpace(start) || !string.IsNullOrWhiteSpace(end)
                    ? string.Join(" - ", new[] { start, end }.Where(s => !string.IsNullOrWhiteSpace(s)))
                    : ReadString(item, "period");

                var bullets = ReadStringList(item, "responsibilities");
                bullets.AddRange(ReadStringList(item, "achievements"));
                if (bullets.Count == 0)
                    bullets.AddRange(ReadStringList(item, "bullets"));

                list.Add(new ExportExperienceItem(
                    ReadString(item, "company"),
                    ReadString(item, "title"),
                    period,
                    bullets.Distinct(StringComparer.Ordinal).ToList()));
            }
            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> ParseProfileProjects(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var val = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val)) list.Add(val);
                    continue;
                }
                if (item.ValueKind != JsonValueKind.Object) continue;

                var name = ReadString(item, "name");
                var desc = ReadString(item, "description");
                var techs = ReadStringList(item, "technologies");
                var text = string.IsNullOrWhiteSpace(name) ? desc : $"{name}: {desc}".TrimEnd(':', ' ');
                if (techs.Count > 0)
                    text = $"{text} ({string.Join(", ", techs)})".Trim();
                if (!string.IsNullOrWhiteSpace(text))
                    list.Add(text);
            }
            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> ParseProfileEducation(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var val = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val)) list.Add(val);
                    continue;
                }
                if (item.ValueKind != JsonValueKind.Object) continue;

                var degree = ReadString(item, "degree");
                var field = ReadString(item, "fieldOfStudy");
                var institution = ReadString(item, "institution");
                var startYear = ReadString(item, "startYear");
                var endYear = ReadString(item, "endYear");

                var degreeText = !string.IsNullOrWhiteSpace(field) && !string.IsNullOrWhiteSpace(degree)
                    ? $"{degree} in {field}"
                    : !string.IsNullOrWhiteSpace(degree) ? degree : field;

                var years = string.Join(" - ", new[] { startYear, endYear }.Where(s => !string.IsNullOrWhiteSpace(s)));
                var full = string.Join(" | ", new[] { degreeText, institution, years }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (!string.IsNullOrWhiteSpace(full))
                    list.Add(full);
            }
            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> ParseStringJsonArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text)) list.Add(text);
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    var title = ReadString(item, "name");
                    if (string.IsNullOrWhiteSpace(title)) title = ReadString(item, "title");
                    var issuer = ReadString(item, "issuer");
                    var joined = string.Join(" - ", new[] { title, issuer }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    if (!string.IsNullOrWhiteSpace(joined)) list.Add(joined);
                }
            }
            return list;
        }
        catch (JsonException)
        {
            return [];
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

    internal static string SanitizeForPdfStandard14(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "";

        var replaced = input
            .Normalize(NormalizationForm.FormKC)
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ')
            .Replace('\u00A0', ' ')
            .Replace("•", "-")
            .Replace("●", "-")
            .Replace("▪", "-")
            .Replace("◦", "-")
            .Replace("‣", "-")
            .Replace("·", "-")
            .Replace("—", "-")
            .Replace("–", "-")
            .Replace("−", "-")
            .Replace("“", "\"")
            .Replace("”", "\"")
            .Replace("‘", "'")
            .Replace("’", "'")
            .Replace("…", "...");

        var decomposed = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            if (ch is >= ' ' and <= '~')
                sb.Append(ch);
            else
                sb.Append(' ');
        }

        return sb.ToString().Trim();
    }

    private sealed class PdfLayoutWriter
    {
        private const double MarginLeft = 48;
        private const double MarginRight = 48;
        private const double MarginTop = 48;
        private const double MarginBottom = 48;

        private readonly PdfDocumentBuilder _builder;
        private readonly PdfDocumentBuilder.AddedFont _regularFont;
        private readonly PdfDocumentBuilder.AddedFont _boldFont;
        private PdfPageBuilder _page;
        private double _y;

        public PdfLayoutWriter(
            PdfDocumentBuilder builder,
            PdfDocumentBuilder.AddedFont regularFont,
            PdfDocumentBuilder.AddedFont boldFont)
        {
            _builder = builder;
            _regularFont = regularFont;
            _boldFont = boldFont;
            _page = _builder.AddPage(PdfPageSize.Letter, isPortrait: true);
            _y = _page.PageSize.Height - MarginTop;
        }

        public void AddSpace(double points)
        {
            _y -= points;
            if (_y < MarginBottom)
                NewPage();
        }

        public void WriteSectionHeader(string title)
        {
            var sanitized = SanitizeForPdfStandard14(title);
            if (string.IsNullOrEmpty(sanitized))
                return;

            AddSpace(6);
            EnsureRoom(22);

            _page.AddText(sanitized, 11, new PdfPoint(MarginLeft, _y), _boldFont);
            _y -= 4;
            _page.SetStrokeColor(180, 188, 200);
            _page.DrawLine(
                new PdfPoint(MarginLeft, _y),
                new PdfPoint(_page.PageSize.Width - MarginRight, _y),
                0.75);
            _page.ResetColor();
            _y -= 13;
        }

        public void WriteWrapped(string text, double fontSize, bool bold, double indent = 0, double extraBottomGap = 2)
        {
            var sanitized = SanitizeForPdfStandard14(text);
            if (string.IsNullOrEmpty(sanitized))
                return;

            var font = bold ? _boldFont : _regularFont;
            var maxWidth = Math.Max(120, _page.PageSize.Width - MarginLeft - MarginRight - indent);
            var lineHeight = fontSize * 1.35;
            var wrappedLines = WrapText(sanitized, fontSize, font, maxWidth);

            foreach (var line in wrappedLines)
            {
                EnsureRoom(lineHeight);
                _page.AddText(line, fontSize, new PdfPoint(MarginLeft + indent, _y), font);
                _y -= lineHeight;
            }

            if (extraBottomGap > 0)
                _y -= extraBottomGap;
        }

        private void EnsureRoom(double neededHeight)
        {
            if (_y - neededHeight < MarginBottom)
                NewPage();
        }

        private void NewPage()
        {
            _page = _builder.AddPage(PdfPageSize.Letter, isPortrait: true);
            _y = _page.PageSize.Height - MarginTop;
        }

        private List<string> WrapText(string text, double fontSize, PdfDocumentBuilder.AddedFont font, double maxWidth)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return [];

            var lines = new List<string>();
            var current = "";

            foreach (var word in words)
            {
                var candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
                if (MeasureWidth(candidate, fontSize, font) <= maxWidth)
                {
                    current = candidate;
                    continue;
                }

                if (!string.IsNullOrEmpty(current))
                {
                    lines.Add(current);
                    current = "";
                }

                if (MeasureWidth(word, fontSize, font) <= maxWidth)
                {
                    current = word;
                }
                else
                {
                    // Break oversized unspaced tokens (such as long URLs) safely by character.
                    var chunk = new StringBuilder();
                    foreach (var ch in word)
                    {
                        var testChunk = chunk.ToString() + ch;
                        if (chunk.Length > 0 && MeasureWidth(testChunk, fontSize, font) > maxWidth)
                        {
                            lines.Add(chunk.ToString());
                            chunk.Clear();
                        }
                        chunk.Append(ch);
                    }
                    current = chunk.ToString();
                }
            }

            if (!string.IsNullOrEmpty(current))
                lines.Add(current);

            return lines;
        }

        private double MeasureWidth(string text, double fontSize, PdfDocumentBuilder.AddedFont font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var letters = _page.MeasureText(text, fontSize, new PdfPoint(0, 0), font);
            if (letters.Count == 0) return 0;
            var last = letters[^1];
            return Math.Max(last.EndBaseLine.X, last.BoundingBox.Right);
        }
    }

    internal sealed record ExportExperienceItem(
        string Company,
        string Title,
        string Period,
        List<string> Bullets);

    internal sealed record TailoredContentModel(
        string Headline,
        string TailoredSummary,
        List<string> PrioritizedSkills,
        List<ExportExperienceItem> HighlightedExperience,
        List<string> HighlightedProjects);

    private sealed record ExportResumeModel(
        string FullName,
        string Headline,
        string ContactLine,
        string Summary,
        List<string> Skills,
        List<ExportExperienceItem> Experience,
        List<string> Projects,
        List<string> Education,
        List<string> Certifications,
        List<string> Achievements,
        bool UseMarkdownLines,
        IReadOnlyList<string> MarkdownLines);
}
