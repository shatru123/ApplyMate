using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class ApplicationAndAnalyticsTests
{
    [Fact]
    public async Task Application_pipeline_enforces_stage_transitions_human_submission_and_timeline_history()
    {
        using var factory = new ApplyMateApiFactory();
        using var client = factory.CreateClient();

        var job = await SeedJobAsync(factory, "app:job1", "Backend Engineer", "PipelineCo");

        // Cannot automatically create in Applied stage
        var autoAppliedRes = await client.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(
            job.Id, null, "Auto submit attempt", "", InitialStage: "Applied"));
        Assert.Equal(HttpStatusCode.BadRequest, autoAppliedRes.StatusCode);

        // Create in Preparing stage
        var createRes = await client.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(
            job.Id, null, "Initial prep", "", RoleCategory: "Backend"));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JobApplication>();
        Assert.NotNull(created);
        Assert.Equal("Preparing", created.Status);
        Assert.Null(created.AppliedAtUtc);

        // Invalid jump Preparing -> Offer is rejected by default state machine
        var badTransition = await client.PutAsJsonAsync($"/api/v1/applications/{created.Id}",
            new UpdateApplicationRequest("Offer", "Jumping straight to offer"));
        Assert.Equal(HttpStatusCode.BadRequest, badTransition.StatusCode);

        // Valid transition: Preparing -> ReadyForReview -> Applied -> Interview
        var readyRes = await client.PutAsJsonAsync($"/api/v1/applications/{created.Id}",
            new UpdateApplicationRequest("ReadyForReview", "Ready for human review"));
        Assert.Equal(HttpStatusCode.OK, readyRes.StatusCode);

        var appliedRes = await client.PutAsJsonAsync($"/api/v1/applications/{created.Id}",
            new UpdateApplicationRequest("Applied", "Submitted by user manually", RecruiterName: "Taylor Recruiter", RecruiterEmail: "taylor@pipelineco.com"));
        Assert.Equal(HttpStatusCode.OK, appliedRes.StatusCode);
        var applied = await appliedRes.Content.ReadFromJsonAsync<JobApplication>();
        Assert.NotNull(applied?.AppliedAtUtc);

        var interviewAt = DateTime.UtcNow.AddDays(2);
        var interviewRes = await client.PutAsJsonAsync($"/api/v1/applications/{created.Id}",
            new UpdateApplicationRequest("Interview", "Technical screen", InterviewAtUtc: interviewAt));
        Assert.Equal(HttpStatusCode.OK, interviewRes.StatusCode);

        // Follow-up task CRUD
        var taskRes = await client.PostAsJsonAsync($"/api/v1/applications/{created.Id}/tasks",
            new CreateFollowUpTaskRequest("Send thank-you note", DateTime.UtcNow.AddDays(-1), "After screen"));
        Assert.Equal(HttpStatusCode.Created, taskRes.StatusCode);
        var task = await taskRes.Content.ReadFromJsonAsync<FollowUpTask>();
        Assert.NotNull(task);

        // Screening answer save
        var answerRes = await client.PostAsJsonAsync($"/api/v1/applications/{created.Id}/answers",
            new SaveApplicationAnswerRequest("Are you authorized to work?", "Yes, authorized.", VerifiedFactsUsed: ["WorkAuthorization"]));
        Assert.Equal(HttpStatusCode.OK, answerRes.StatusCode);

        // Verify detail endpoint has full events timeline and tasks
        var detail = await client.GetFromJsonAsync<ApplicationDetailDto>($"/api/v1/applications/{created.Id}");
        Assert.NotNull(detail);
        Assert.True(detail.Events.Count >= 4);
        Assert.Single(detail.Tasks);
        Assert.Contains("Offer", detail.AllowedNextStages);

        // CSV Export sanitizes formula injection payloads
        await client.PutAsJsonAsync($"/api/v1/applications/{created.Id}",
            new UpdateApplicationRequest("Interview", "=CMD|' /C calc'!A0"));
        var csvRes = await client.GetAsync("/api/v1/applications/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode);
        var csv = await csvRes.Content.ReadAsStringAsync();
        Assert.Contains("'=CMD", csv);

        // Analytics reflects actual stored metrics
        var analytics = await client.GetFromJsonAsync<AnalyticsOverviewDto>("/api/v1/analytics/overview");
        Assert.NotNull(analytics);
        Assert.Equal(1, analytics.ApplicationsTotal);
        Assert.Equal(1, analytics.ApplicationsSubmitted);
        Assert.Equal(1, analytics.InterviewsReceived);
        Assert.Equal(100.0, analytics.ConversionRates.SubmittedToInterviewPct);
        Assert.Equal(1, analytics.FollowUpsDueCount);
        Assert.Equal(1, analytics.UpcomingInterviewsCount);

        // Delete application
        var delRes = await client.DeleteAsync($"/api/v1/applications/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);
    }

    [Fact]
    public async Task Ai_assistant_and_interview_prep_work_with_mocked_gemini_interactions_and_handle_unconfigured_state()
    {
        // 1. Without Gemini key: cover letter returns 400 GEMINI_NOT_CONFIGURED, while interview prep uses deterministic grounded templates
        using (var noKeyFactory = new ApplyMateApiFactory())
        {
            using var noKeyClient = noKeyFactory.CreateClient();
            var job = await SeedJobAsync(noKeyFactory, "prep:nokey", "Senior Backend Engineer", "NoKeyCo");
            var appRes = await noKeyClient.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(job.Id, null, "", ""));
            var app = await appRes.Content.ReadFromJsonAsync<JobApplication>();

            var coverRes = await noKeyClient.PostAsync($"/api/v1/applications/{app!.Id}/draft-cover-letter", null);
            Assert.Equal(HttpStatusCode.BadRequest, coverRes.StatusCode);

            var prepRes = await noKeyClient.PostAsJsonAsync("/api/v1/interview-prep/generate",
                new GenerateInterviewPrepRequest(app.Id, null, ["Technical", "Behavioral"], 1));
            Assert.Equal(HttpStatusCode.OK, prepRes.StatusCode);
            var prepJson = await prepRes.Content.ReadAsStringAsync();
            Assert.Contains("DeterministicTemplate", prepJson);
        }

        // 2. With mocked Gemini Interactions API handler: AI cover letter, screening question, outreach, interview questions & evaluation all succeed
        var geminiHandler = new DelegatingStubHttpMessageHandler((req, _) =>
        {
            var body = req.Content!.ReadAsStringAsync().Result;
            string outputText;
            if (body.Contains("cover letter", StringComparison.OrdinalIgnoreCase))
            {
                outputText = "Dear Hiring Team at MockCo, I am excited to apply using my verified C# and PostgreSQL experience.";
            }
            else if (body.Contains("SCREENING QUESTION", StringComparison.OrdinalIgnoreCase))
            {
                outputText = JsonSerializer.Serialize(new
                {
                    questionIntent = "Confirm PostgreSQL production experience",
                    verifiedFactsUsed = new[] { "Skills: PostgreSQL", "6 years experience" },
                    draftAnswer = "I have 6 years of backend engineering experience including production PostgreSQL.",
                    assumptionsOrMissingInfo = new[] { "Verify specific database scale numbers before submitting." },
                    requiresManualInput = false
                });
            }
            else if (body.Contains("outreach message", StringComparison.OrdinalIgnoreCase))
            {
                outputText = JsonSerializer.Serialize(new
                {
                    subject = "Senior .NET Engineer Application - Verified Candidate",
                    body = "Hi Alex, reaching out regarding the Senior .NET Engineer opening at MockCo.",
                    verifiedFactsReferenced = new[] { "C#", ".NET" },
                    reviewChecklist = new[] { "Verify recipient name" }
                });
            }
            else if (body.Contains("Evaluate the candidate's draft answer", StringComparison.OrdinalIgnoreCase))
            {
                outputText = JsonSerializer.Serialize(new
                {
                    scoreOutOfTen = 8,
                    strengths = new[] { "Clear STAR structure", "Grounded in verified PostgreSQL experience" },
                    gapsOrRisks = new[] { "Add specific verification steps taken." },
                    improvedStarOutline = "Situation -> Task -> Action -> Result",
                    likelyFollowUpQuestion = "How did you monitor index bloat?"
                });
            }
            else
            {
                outputText = JsonSerializer.Serialize(new
                {
                    questions = new[]
                    {
                        new
                        {
                            category = "Technical",
                            question = "How would you optimize a slow PostgreSQL query in a .NET service at MockCo?",
                            rationale = "Directly tests PostgreSQL and .NET depth.",
                            starSituationHint = "Recall a slow query in your verified backend role.",
                            starTaskHint = "Explain latency target.",
                            starActionHint = "Describe EXPLAIN ANALYZE and indexing.",
                            starResultHint = "Report verified outcome only.",
                            groundedCandidateFacts = new[] { "PostgreSQL", "C#" },
                            gapsToVerify = Array.Empty<string>()
                        }
                    }
                });
            }

            var interaction = JsonSerializer.Serialize(new
            {
                id = "int_ai_1",
                model = "gemini-4-hydrogen",
                status = "completed",
                steps = new[]
                {
                    new { type = "model_output", content = new[] { new { type = "text", text = outputText } } }
                },
                usage = new { total_input_tokens = 100, total_output_tokens = 80, total_tokens = 180 }
            });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(interaction, Encoding.UTF8, "application/json")
            });
        });

        using var aiFactory = new ApplyMateApiFactory(
            new Dictionary<string, string?>
            {
                ["Gemini:ApiKey"] = "mock-key",
                ["Gemini:Model"] = "gemini-4-hydrogen"
            },
            geminiHandler: geminiHandler);
        using var aiClient = aiFactory.CreateClient();

        await aiClient.PutAsJsonAsync("/api/v1/candidate/profile", new CandidateProfileRequest(
            "Jordan Test", "jordan@example.com", "+15553334444", "Senior .NET Engineer",
            "6 years building PostgreSQL and .NET APIs.", 6, ["C#", ".NET", "PostgreSQL"], ["Remote"],
            true, "30 days", null, "[]", "[]"));

        var aiJob = await SeedJobAsync(aiFactory, "ai:job1", "Senior .NET Engineer", "MockCo");
        var aiAppRes = await aiClient.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(aiJob.Id, null, "", ""));
        var aiApp = await aiAppRes.Content.ReadFromJsonAsync<JobApplication>();

        // Cover letter
        var clRes = await aiClient.PostAsync($"/api/v1/applications/{aiApp!.Id}/draft-cover-letter", null);
        Assert.Equal(HttpStatusCode.OK, clRes.StatusCode);
        Assert.Contains("MockCo", await clRes.Content.ReadAsStringAsync());

        // Screening question
        var sqRes = await aiClient.PostAsJsonAsync("/api/v1/ai/screening-question",
            new ScreeningQuestionRequest(aiApp.Id, null, "Describe your PostgreSQL experience."));
        Assert.Equal(HttpStatusCode.OK, sqRes.StatusCode);
        Assert.Contains("6 years", await sqRes.Content.ReadAsStringAsync());

        // Outreach draft
        var outRes = await aiClient.PostAsJsonAsync("/api/v1/ai/outreach-draft",
            new DraftOutreachRequest(aiApp.Id, null, "RecruiterOutreach", "Alex"));
        Assert.Equal(HttpStatusCode.OK, outRes.StatusCode);
        Assert.Contains("MockCo", await outRes.Content.ReadAsStringAsync());

        // Interview prep generation + answer evaluation
        var genRes = await aiClient.PostAsJsonAsync("/api/v1/interview-prep/generate",
            new GenerateInterviewPrepRequest(aiApp.Id, null, ["Technical"], 1));
        Assert.Equal(HttpStatusCode.OK, genRes.StatusCode);
        using var genDoc = JsonDocument.Parse(await genRes.Content.ReadAsStringAsync());
        Assert.Equal("Gemini", genDoc.RootElement.GetProperty("source").GetString());
        var itemId = genDoc.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();

        var evalRes = await aiClient.PostAsJsonAsync($"/api/v1/interview-prep/{itemId}/evaluate",
            new EvaluateInterviewAnswerRequest("I ran EXPLAIN ANALYZE on our PostgreSQL query and added a composite index."));
        Assert.Equal(HttpStatusCode.OK, evalRes.StatusCode);
        var evalJson = await evalRes.Content.ReadAsStringAsync();
        Assert.Contains("scoreOutOfTen", evalJson);

        // AI status records token usage without leaking API key
        var statusJson = await aiClient.GetStringAsync("/api/v1/ai/status");
        Assert.DoesNotContain("mock-key", statusJson);
        Assert.Contains("totalCalls", statusJson);
    }

    private static async Task<JobPosting> SeedJobAsync(ApplyMateApiFactory factory, string externalId, string title, string company)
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
            Description = $"Looking for {title} with C# and PostgreSQL.",
            IsRemote = true,
            WorkMode = "Remote",
            Skills = ["C#", "PostgreSQL"]
        };
        db.JobPostings.Add(job);
        await db.SaveChangesAsync();
        return job;
    }
}
