using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class ProfileAndResumeTests
{
    [Fact]
    public async Task Profile_validates_inputs_and_computes_completeness()
    {
        using var factory = new ApplyMateApiFactory();
        using var client = factory.CreateClient();

        var initial = await client.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
        Assert.NotNull(initial);
        Assert.Equal(0, initial.Completeness.Score);
        Assert.NotEmpty(initial.Completeness.MissingSections);

        var invalidEmail = new CandidateProfileRequest(
            "Jane Doe", "not-an-email", "+15551234567", "Backend Engineer", "Summary",
            5, ["C#"], ["Remote"], true, "30 days", "$150k", "[]", "[]");
        var badEmailRes = await client.PutAsJsonAsync("/api/v1/candidate/profile", invalidEmail);
        Assert.Equal(HttpStatusCode.BadRequest, badEmailRes.StatusCode);

        var unsafeUrl = new CandidateProfileRequest(
            "Jane Doe", "jane@example.com", "+15551234567", "Backend Engineer", "Summary",
            5, ["C#"], ["Remote"], true, "30 days", "$150k", "[]", "[]",
            LinkedInUrl: "javascript:alert(1)");
        var badUrlRes = await client.PutAsJsonAsync("/api/v1/candidate/profile", unsafeUrl);
        Assert.Equal(HttpStatusCode.BadRequest, badUrlRes.StatusCode);

        var valid = new CandidateProfileRequest(
            FullName: "Jane Doe",
            Email: "jane@example.com",
            Phone: "+15551234567",
            Headline: "Senior .NET Platform Engineer",
            Summary: "Distributed backend systems engineer specializing in ASP.NET Core and PostgreSQL.",
            YearsExperience: 6.5,
            Skills: ["C#", ".NET", "ASP.NET Core", "PostgreSQL", "Docker"],
            Locations: ["Remote", "New York"],
            RemotePreferred: true,
            NoticePeriod: "30 days",
            ExpectedSalary: "$160,000",
            EmploymentHistoryJson: """[{"company":"Acme Cloud","title":"Senior Engineer","startDate":"2022-01","endDate":"Present","responsibilities":["Built APIs"]}]""",
            EducationJson: """[{"institution":"State Tech","degree":"B.S. Computer Science","endYear":"2019"}]""",
            PreferredWorkModes: ["Remote", "Hybrid"],
            PreferredJobTitles: ["Senior .NET Engineer", "Backend Engineer"],
            EmploymentTypes: ["Full-time"],
            WorkAuthorization: "Authorized to work in US",
            LinkedInUrl: "https://linkedin.com/in/janedoe",
            GitHubUrl: "https://github.com/janedoe",
            ProjectsJson: """[{"name":"ApplyMate","technologies":["C#","Next.js"]}]""",
            CertificationsJson: """[{"name":"AWS Solutions Architect"}]""");

        var putRes = await client.PutAsJsonAsync("/api/v1/candidate/profile", valid);
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);
        var updated = await putRes.Content.ReadFromJsonAsync<CandidateProfileResponse>();
        Assert.NotNull(updated);
        Assert.Equal(100, updated.Completeness.Score);
        Assert.Empty(updated.Completeness.MissingSections);
        Assert.Equal("Authorized to work in US", updated.WorkAuthorization);
    }

    [Fact]
    public async Task Pdf_and_docx_resume_uploads_extract_text_create_suggestions_and_preserve_verified_profile()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"applymate_resumes_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var factory = new ApplyMateApiFactory(new Dictionary<string, string?>
            {
                ["Storage:ResumePath"] = tempRoot
            });
            using var client = factory.CreateClient();

            // Set initial verified profile
            var initialReq = new CandidateProfileRequest(
                "Verified Candidate", "verified@example.com", "+15550001111", "Verified Headline",
                "Verified summary that must not be overwritten.", 5, ["C#"], ["Remote"],
                true, "30 days", null, "[]", "[]");
            await client.PutAsJsonAsync("/api/v1/candidate/profile", initialReq);

            // 1. Upload valid PDF without applyToProfile=true
            var pdfBytes = BuildSamplePdfBytes(
                "Alex Morgan",
                "alex@example.com | +1 555-222-3333",
                "Senior Backend Engineer",
                "EXPERIENCE",
                "Acme Corp - Senior .NET Engineer (2021 - Present)",
                "Built microservices with C#, ASP.NET Core, PostgreSQL, Docker, and Kubernetes.",
                "EDUCATION",
                "B.S. Computer Science - Tech University (2018)");

            using (var form = new MultipartFormDataContent())
            {
                var content = new ByteArrayContent(pdfBytes);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                form.Add(content, "file", "alex-resume.pdf");
                form.Add(new StringContent("Backend v1"), "versionLabel");
                form.Add(new StringContent("Senior .NET Engineer"), "targetRole");

                var pdfRes = await client.PostAsync("/api/v1/resumes", form);
                Assert.Equal(HttpStatusCode.OK, pdfRes.StatusCode);
                var upload = await pdfRes.Content.ReadFromJsonAsync<ResumeUploadResponse>();
                Assert.NotNull(upload);
                Assert.Equal("alex-resume.pdf", upload.FileName);
                Assert.True(upload.ExtractedCharacters > 50);
                Assert.True(upload.SuggestionsCreated > 0);
                Assert.False(upload.AppliedToProfile);
                // Verified profile must remain intact until candidate approves suggestion!
                Assert.Equal("Verified Candidate", upload.Profile.FullName);
                Assert.Contains("C#", upload.ParsedProfile.Skills);
                Assert.Contains("PostgreSQL", upload.ParsedProfile.Skills);
            }

            // 2. Upload valid DOCX
            var docxBytes = BuildSampleDocxBytes(
                "Alex Morgan",
                "Skills: TypeScript, React, Next.js, PostgreSQL, Docker",
                "Projects: Built ApplyMate workflow platform.");

            Guid docxId;
            using (var form = new MultipartFormDataContent())
            {
                var content = new ByteArrayContent(docxBytes);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.wordprocessingml.document");
                form.Add(content, "file", "alex-resume.docx");
                form.Add(new StringContent("Fullstack v2"), "versionLabel");

                var docxRes = await client.PostAsync("/api/v1/resumes", form);
                Assert.Equal(HttpStatusCode.OK, docxRes.StatusCode);
                var upload = await docxRes.Content.ReadFromJsonAsync<ResumeUploadResponse>();
                Assert.NotNull(upload);
                docxId = upload.ResumeId;
                Assert.Contains("TypeScript", upload.ParsedProfile.Skills);
            }

            // 3. Review pending suggestions (approve one, verify verified profile updates)
            var suggestions = await client.GetFromJsonAsync<List<CandidateSuggestion>>("/api/v1/candidate/suggestions");
            Assert.NotNull(suggestions);
            var headlineSuggestion = suggestions.FirstOrDefault(s => s.FieldName == "headline" && s.Status == "Pending");
            Assert.NotNull(headlineSuggestion);

            var reviewRes = await client.PostAsJsonAsync(
                $"/api/v1/candidate/suggestions/{headlineSuggestion.Id}/review",
                new ReviewSuggestionRequest(Approve: true, OverrideValueJson: JsonSerializer.Serialize("Principal .NET Engineer")));
            Assert.Equal(HttpStatusCode.OK, reviewRes.StatusCode);

            var profileAfter = await client.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
            Assert.Equal("Principal .NET Engineer", profileAfter!.Headline);

            // 4. Download, metadata patch, reparse, and delete
            var patchRes = await client.PatchAsJsonAsync($"/api/v1/resumes/{docxId}", new UpdateResumeMetadataRequest("Fullstack Primary", "Staff Engineer", true));
            Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);

            var downloadRes = await client.GetAsync($"/api/v1/resumes/{docxId}/download");
            Assert.Equal(HttpStatusCode.OK, downloadRes.StatusCode);
            Assert.True((await downloadRes.Content.ReadAsByteArrayAsync()).Length > 100);

            var reparseRes = await client.PostAsync($"/api/v1/resumes/{docxId}/reparse", null);
            Assert.Equal(HttpStatusCode.OK, reparseRes.StatusCode);

            var deleteRes = await client.DeleteAsync($"/api/v1/resumes/{docxId}");
            Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);
            Assert.Single(Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Rejects_spoofed_magic_bytes_corrupted_docx_and_scanned_empty_pdf()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"applymate_badresumes_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var factory = new ApplyMateApiFactory(new Dictionary<string, string?>
            {
                ["Storage:ResumePath"] = tempRoot
            });
            using var client = factory.CreateClient();

            // 1. Plain text disguised as .pdf
            using (var form = new MultipartFormDataContent())
            {
                form.Add(new ByteArrayContent("Not actually a PDF header"u8.ToArray()), "file", "fake.pdf");
                var res = await client.PostAsync("/api/v1/resumes", form);
                Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            }

            // 2. Random bytes disguised as .docx
            using (var form = new MultipartFormDataContent())
            {
                form.Add(new ByteArrayContent([0x50, 0x4B, 0x03, 0x04, 0x00, 0x01]), "file", "broken.docx");
                var res = await client.PostAsync("/api/v1/resumes", form);
                Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            }

            // 3. Valid PDF with zero text (simulating scanned/image-only PDF)
            var emptyPdf = BuildEmptyPdfBytes();
            using (var form = new MultipartFormDataContent())
            {
                form.Add(new ByteArrayContent(emptyPdf), "file", "scanned.pdf");
                var res = await client.PostAsync("/api/v1/resumes", form);
                Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
                var body = await res.Content.ReadAsStringAsync();
                Assert.Contains("Scanned/image-only PDFs", body, StringComparison.OrdinalIgnoreCase);
            }

            // Failed uploads must not leave orphan files behind
            Assert.Empty(Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Tailored_resume_workflow_edits_and_exports_valid_pdf_and_docx()
    {
        var geminiHandler = new DelegatingStubHttpMessageHandler((req, _) =>
        {
            var bodyText = req.Content!.ReadAsStringAsync().Result;
            string jsonOutput;
            if (bodyText.Contains("Analyze this job posting", StringComparison.OrdinalIgnoreCase))
            {
                jsonOutput = JsonSerializer.Serialize(new
                {
                    roleSummary = "Senior .NET Platform Engineer role.",
                    seniorityLevel = "Senior",
                    minYearsExperience = 5,
                    requiredSkills = new[] { "C#", ".NET", "PostgreSQL", "Kubernetes" },
                    preferredSkills = new[] { "OpenTelemetry" },
                    keyResponsibilities = new[] { "Design resilient APIs" },
                    uncertaintiesOrAmbiguities = Array.Empty<string>()
                });
            }
            else if (bodyText.Contains("improvement suggestions", StringComparison.OrdinalIgnoreCase))
            {
                jsonOutput = JsonSerializer.Serialize(new
                {
                    summaryRecommendation = "Emphasize verified ASP.NET Core and PostgreSQL experience.",
                    keywordsToHighlight = new[] { "C#", "PostgreSQL" },
                    bulletImprovements = new[]
                    {
                        new
                        {
                            section = "Experience",
                            currentObservation = "Mentions API work",
                            suggestedImprovement = "Highlight verified PostgreSQL indexing work without inventing metrics.",
                            requiresCandidateConfirmation = true
                        }
                    },
                    missingEvidenceWarnings = new[] { "Kubernetes not verified in profile." }
                });
            }
            else
            {
                jsonOutput = JsonSerializer.Serialize(new
                {
                    headline = "Senior .NET & PostgreSQL Backend Engineer",
                    tailoredSummary = "Backend engineer with 7 years of verified C# and PostgreSQL delivery.",
                    prioritizedSkills = new[] { "C#", ".NET", "PostgreSQL", "Docker" },
                    highlightedExperience = new[]
                    {
                        new
                        {
                            company = "Acme Cloud",
                            title = "Senior .NET Engineer",
                            period = "2021 - Present",
                            bullets = new[] { "Architected C# and PostgreSQL microservices." }
                        }
                    },
                    highlightedProjects = new[] { "Distributed Order Processor" },
                    improvementSuggestions = new[] { "Clarify any Kubernetes familiarity before applying." },
                    missingRequirementsWarnings = new[] { "Kubernetes is listed in the vacancy but absent from verified profile." }
                });
            }

            var interactionResponse = JsonSerializer.Serialize(new
            {
                id = "int_tailor_1",
                model = "gemini-4-hydrogen",
                status = "completed",
                steps = new[]
                {
                    new { type = "model_output", content = new[] { new { type = "text", text = jsonOutput } } }
                },
                usage = new { total_input_tokens = 200, total_output_tokens = 150, total_tokens = 350 }
            });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(interactionResponse, Encoding.UTF8, "application/json")
            });
        });

        using var factory = new ApplyMateApiFactory(
            new Dictionary<string, string?>
            {
                ["Gemini:ApiKey"] = "mock-gemini-key",
                ["Gemini:Model"] = "gemini-4-hydrogen"
            },
            geminiHandler: geminiHandler);

        using var client = factory.CreateClient();

        await client.PutAsJsonAsync("/api/v1/candidate/profile", new CandidateProfileRequest(
            "Jane Verified", "jane@example.com", "+15559998888", "Senior .NET Engineer",
            "Verified backend engineer.", 7, ["C#", ".NET", "PostgreSQL", "Docker"], ["Remote"],
            true, "30 days", null,
            """[{"company":"Acme Cloud","title":"Senior .NET Engineer","startDate":"2021","endDate":"Present","responsibilities":["Built C# APIs"]}]""",
            """[{"institution":"Tech Univ","degree":"B.S. CS","endYear":"2018"}]"""));

        var job = await SeedJobAsync(factory, "greenhouse:tailor-1", "Senior .NET Engineer", "CloudCo", ["C#", ".NET", "PostgreSQL", "Kubernetes"]);

        var createRes = await client.PostAsJsonAsync("/api/v1/resumes/tailored", new CreateTailoredResumeRequest(job.Id));
        var createBody = await createRes.Content.ReadAsStringAsync();
        Assert.True(createRes.StatusCode == HttpStatusCode.Created, $"Expected 201 Created, got {createRes.StatusCode}: {createBody}");
        var tailored = JsonSerializer.Deserialize<TailoredResume>(createBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(tailored);
        Assert.Contains("Kubernetes", tailored.ImprovementSuggestionsJson);
        Assert.Contains("Jane Verified", tailored.RenderedMarkdown);

        // User edits tailored resume
        var editRes = await client.PutAsJsonAsync(
            $"/api/v1/resumes/tailored/{tailored.Id}",
            new UpdateTailoredResumeRequest("CloudCo Tailored Resume", tailored.RenderedMarkdown + "\n- Verified PostgreSQL tuning"));
        Assert.Equal(HttpStatusCode.OK, editRes.StatusCode);

        // Export as PDF and verify PdfPig can read it back with edited text
        var pdfRes = await client.GetAsync($"/api/v1/resumes/tailored/{tailored.Id}/export?format=pdf");
        Assert.Equal(HttpStatusCode.OK, pdfRes.StatusCode);
        var pdfBytes = await pdfRes.Content.ReadAsByteArrayAsync();
        using (var pdfDoc = PdfDocument.Open(pdfBytes))
        {
            var extracted = string.Join("\n", pdfDoc.GetPages().Select(p => p.Text));
            Assert.Contains("Jane Verified", extracted);
            Assert.Contains("Verified PostgreSQL tuning", extracted);
        }

        // Export as DOCX and verify OpenXML can open it cleanly
        var docxRes = await client.GetAsync($"/api/v1/resumes/tailored/{tailored.Id}/export?format=docx");
        Assert.Equal(HttpStatusCode.OK, docxRes.StatusCode);
        var docxBytes = await docxRes.Content.ReadAsByteArrayAsync();
        using var ms = new MemoryStream(docxBytes);
        using var wordDoc = WordprocessingDocument.Open(ms, false);
        var docText = wordDoc.MainDocumentPart?.Document?.Body?.InnerText ?? "";
        Assert.Contains("Jane Verified", docText);
    }

    [Fact]
    public async Task Workspace_backup_restores_original_resume_bytes_and_sha256()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"applymate_backup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var factory = new ApplyMateApiFactory(new Dictionary<string, string?>
            {
                ["Storage:ResumePath"] = tempRoot
            });
            using var client = factory.CreateClient();

            var pdfBytes = BuildSamplePdfBytes(
                "Backup Candidate",
                "backup@example.com",
                "Senior .NET Engineer",
                "C# ASP.NET Core PostgreSQL Docker");

            Guid resumeId;
            using (var form = new MultipartFormDataContent())
            {
                var content = new ByteArrayContent(pdfBytes);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                form.Add(content, "file", "backup-candidate.pdf");
                form.Add(new StringContent("Portable Backup Resume"), "versionLabel");

                var uploadResponse = await client.PostAsync("/api/v1/resumes", form);
                Assert.Equal(HttpStatusCode.OK, uploadResponse.StatusCode);
                var upload = await uploadResponse.Content.ReadFromJsonAsync<ResumeUploadResponse>();
                Assert.NotNull(upload);
                resumeId = upload.ResumeId;
            }

            var exportResponse = await client.GetAsync("/api/v1/data/export");
            Assert.Equal(HttpStatusCode.OK, exportResponse.StatusCode);
            using var backup = JsonDocument.Parse(await exportResponse.Content.ReadAsStringAsync());
            var root = backup.RootElement;
            Assert.Equal("1.1", root.GetProperty("schemaVersion").GetString());
            var resumeBackup = root.GetProperty("resumes").EnumerateArray().Single();
            Assert.Equal(Convert.ToBase64String(pdfBytes), resumeBackup.GetProperty("fileContentBase64").GetString());
            Assert.DoesNotContain("StoragePath", resumeBackup.GetRawText(), StringComparison.OrdinalIgnoreCase);

            var expectedHash = Convert.ToHexString(SHA256.HashData(pdfBytes)).ToLowerInvariant();
            Assert.Equal(expectedHash, resumeBackup.GetProperty("fileSha256").GetString());

            var resetResponse = await client.PostAsJsonAsync(
                "/api/v1/data/reset",
                new ConfirmResetRequest(true, "DELETE ALL LOCAL DATA"));
            Assert.Equal(HttpStatusCode.OK, resetResponse.StatusCode);

            var importResponse = await client.PostAsJsonAsync("/api/v1/data/import", root);
            Assert.Equal(HttpStatusCode.OK, importResponse.StatusCode);

            var downloadResponse = await client.GetAsync($"/api/v1/resumes/{resumeId}/download");
            Assert.Equal(HttpStatusCode.OK, downloadResponse.StatusCode);
            var restoredBytes = await downloadResponse.Content.ReadAsByteArrayAsync();
            Assert.Equal(pdfBytes, restoredBytes);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static async Task<JobPosting> SeedJobAsync(ApplyMateApiFactory factory, string externalId, string title, string company, List<string> skills)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new JobPosting
        {
            ExternalId = externalId,
            Source = "greenhouse",
            Company = company,
            Title = title,
            Location = "Remote",
            Url = "https://example.com/jobs/1",
            Description = $"We are looking for a {title} with {string.Join(", ", skills)}.",
            IsRemote = true,
            WorkMode = "Remote",
            Skills = skills
        };
        db.JobPostings.Add(job);
        await db.SaveChangesAsync();
        return job;
    }

    internal static byte[] BuildSamplePdfBytes(params string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.Letter);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var y = 740.0;
        foreach (var line in lines)
        {
            page.AddText(line, 11, new PdfPoint(50, y), font);
            y -= 18;
        }
        return builder.Build();
    }

    private static byte[] BuildEmptyPdfBytes()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.Letter);
        return builder.Build();
    }

    private static byte[] BuildSampleDocxBytes(params string[] paragraphs)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(paragraphs.Select(p => new Paragraph(new Run(new Text(p))))));
            main.Document.Save();
        }
        return ms.ToArray();
    }
}
