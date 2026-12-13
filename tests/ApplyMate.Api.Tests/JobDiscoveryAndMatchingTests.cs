using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class JobDiscoveryAndMatchingTests
{
    [Fact]
    public void SkillTaxonomy_disambiguates_short_tokens_and_extracts_required_vs_preferred()
    {
        const string description = """
            Requirements:
            - 5+ years of experience with C#, ASP.NET Core, PostgreSQL, and Docker.
            - Good communication and clean coding skills.
            Nice to have:
            - Kubernetes and OpenTelemetry experience is preferred.
            Remote - Full-time. Compensation: $150,000 - $180,000.
            """;

        var (required, preferred) = SkillTaxonomy.ExtractRequiredAndPreferredSkills("Senior .NET Engineer", description);

        Assert.Contains("C#", required);
        Assert.Contains("ASP.NET Core", required);
        Assert.Contains("PostgreSQL", required);
        Assert.Contains("Docker", required);
        Assert.DoesNotContain("Go", required); // "Good" must NOT trigger "Go"
        Assert.DoesNotContain("C", required);  // "clean" or "coding" must NOT trigger "C"
        Assert.Contains("Kubernetes", preferred);
        Assert.Contains("OpenTelemetry", preferred);

        Assert.Equal("Remote", SkillTaxonomy.ExtractWorkMode("Senior .NET Engineer", "Remote", description, null));
        Assert.Equal("Full-time", SkillTaxonomy.ExtractEmploymentType("Senior .NET Engineer", description, null));
        Assert.Equal(5, SkillTaxonomy.ExtractMinYearsExperience("Senior .NET Engineer", description));
        Assert.Equal("Senior", SkillTaxonomy.ExtractExperienceLevel("Senior .NET Engineer", description));
        Assert.Contains("150,000", SkillTaxonomy.ExtractCompensationText(null, description) ?? "");
    }

    [Fact]
    public async Task Discovery_supports_seven_providers_deduplicates_handles_errors_and_persists_runs()
    {
        var jobsHandler = new DelegatingStubHttpMessageHandler((req, _) =>
        {
            var url = req.RequestMessageUriOrFallback();
            if (url.Contains("boards-api.greenhouse.io/v1/boards/acme"))
            {
                return Task.FromResult(JsonResponse(new
                {
                    jobs = new object[]
                    {
                        new
                        {
                            id = 101,
                            title = "Senior .NET Engineer",
                            absolute_url = "https://boards.greenhouse.io/acme/jobs/101?utm_source=test",
                            location = new { name = "Remote - US" },
                            content = "<p>Requirements: C#, .NET, PostgreSQL, Docker. 4+ years experience.</p>"
                        },
                        new
                        {
                            id = 102,
                            title = "Unsafe Link Role",
                            absolute_url = "javascript:alert(1)",
                            location = (object?)null, // missing optional field must not crash or discard job
                            content = "<p>Backend role with Python.</p>"
                        }
                    }
                }));
            }

            if (url.Contains("api.lever.co/v0/postings/beta"))
            {
                return Task.FromResult(JsonResponse(new[]
                {
                    new
                    {
                        id = "lev-1",
                        text = "Platform Engineer",
                        hostedUrl = "https://jobs.lever.co/beta/lev-1",
                        categories = new { location = "Hybrid - New York", commitment = "Full-time" },
                        descriptionPlain = "Looking for Kubernetes, Terraform, Go, and AWS."
                    }
                }));
            }

            if (url.Contains("api.ashbyhq.com/posting-api/job-board/gamma"))
            {
                return Task.FromResult(JsonResponse(new
                {
                    jobs = new object[]
                    {
                        new
                        {
                            id = "ash-1",
                            title = "Senior .NET Engineer",
                            location = "Remote - US",
                            isRemote = true,
                            jobUrl = "https://boards.greenhouse.io/acme/jobs/101", // duplicate canonical URL test
                            descriptionPlain = "C#, .NET, PostgreSQL",
                            employmentType = "FullTime"
                        },
                        new
                        {
                            id = "ash-2",
                            title = "Staff Distributed Systems Engineer",
                            location = "Remote",
                            isRemote = true,
                            jobUrl = "https://jobs.ashbyhq.com/gamma/ash-2",
                            descriptionPlain = "PostgreSQL, Kafka, Docker, Kubernetes",
                            employmentType = "FullTime",
                            compensation = new { compensationTierSummary = "$190k - $220k" }
                        }
                    }
                }));
            }

            if (url.Contains("api.smartrecruiters.com/v1/companies/delta"))
            {
                return Task.FromResult(JsonResponse(new
                {
                    totalFound = 1,
                    content = new[]
                    {
                        new
                        {
                            id = "sr-1",
                            name = "Backend C# Developer",
                            location = new { city = "London", country = "UK", remote = false },
                            typeOfEmployment = new { label = "Full-time" },
                            experienceLevel = new { label = "Mid-Senior level" },
                            ref_ = "https://jobs.smartrecruiters.com/delta/sr-1",
                            applyUrl = "https://jobs.smartrecruiters.com/delta/sr-1"
                        }
                    }
                }));
            }

            if (url.Contains("remotive.com/api/remote-jobs"))
            {
                return Task.FromResult(JsonResponse(new
                {
                    jobs = new[]
                    {
                        new
                        {
                            id = 9001,
                            title = "Remote TypeScript Engineer",
                            company_name = "RemotiveCo",
                            url = "https://remotive.com/remote-jobs/9001",
                            candidate_required_location = "Worldwide",
                            job_type = "full_time",
                            description = "<p>TypeScript, React, Next.js, Node.js</p>"
                        }
                    }
                }));
            }

            if (url.Contains("broken-board"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var factory = new ApplyMateApiFactory(jobsHandler: jobsHandler);
        using var client = factory.CreateClient();

        // Save sources including one failing board
        var s1 = await client.PostAsJsonAsync("/api/v1/jobs/sources", new CreateJobSourceRequest("greenhouse", "acme", "Acme Corp"));
        Assert.Equal(HttpStatusCode.Created, s1.StatusCode);

        var dup = await client.PostAsJsonAsync("/api/v1/jobs/sources", new CreateJobSourceRequest("greenhouse", "acme"));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var badSlug = await client.PostAsJsonAsync("/api/v1/jobs/sources", new CreateJobSourceRequest("greenhouse", "../etc/passwd"));
        Assert.Equal(HttpStatusCode.BadRequest, badSlug.StatusCode);

        await client.PostAsJsonAsync("/api/v1/jobs/sources", new CreateJobSourceRequest("greenhouse", "broken-board"));

        var discoverRes = await client.PostAsJsonAsync("/api/v1/jobs/discover", new JobDiscoveryRequest(
            GreenhouseBoards: ["acme", "broken-board"],
            LeverBoards: ["beta"],
            AshbyBoards: ["gamma"],
            SmartRecruitersBoards: ["delta"],
            IncludeRemotive: true,
            UseSavedSources: true));

        Assert.Equal(HttpStatusCode.OK, discoverRes.StatusCode);
        using var discoverJson = JsonDocument.Parse(await discoverRes.Content.ReadAsStringAsync());
        var root = discoverJson.RootElement;

        // Deduplicated canonical URL (ash-1 matched acme 101)
        Assert.Equal(6, root.GetProperty("added").GetInt32());
        Assert.True(root.GetProperty("duplicatesSkipped").GetInt32() >= 1);
        Assert.Equal("Partial", root.GetProperty("status").GetString());

        // Unsafe javascript: URL sanitized and marked Broken
        var jobs = await client.GetFromJsonAsync<List<JobPosting>>("/api/v1/jobs?pageSize=50");
        Assert.NotNull(jobs);
        var unsafeJob = jobs.Single(j => j.Title == "Unsafe Link Role");
        Assert.Equal("Broken", unsafeJob.LinkStatus);
        Assert.Equal("", unsafeJob.Url);

        // Discovery runs recorded
        var runs = await client.GetFromJsonAsync<List<DiscoveryRun>>("/api/v1/jobs/discovery-runs");
        Assert.NotNull(runs);
        Assert.Single(runs);
    }

    [Fact]
    public async Task Matching_scores_all_dimensions_and_excludes_dismissed_jobs_until_restored()
    {
        using var factory = new ApplyMateApiFactory();
        using var client = factory.CreateClient();

        await client.PutAsJsonAsync("/api/v1/candidate/profile", new CandidateProfileRequest(
            FullName: "Sam Dev",
            Email: "sam@example.com",
            Phone: "+15551112222",
            Headline: "Senior .NET Backend Engineer",
            Summary: "Distributed backend systems",
            YearsExperience: 6,
            Skills: ["C#", ".NET", "ASP.NET Core", "PostgreSQL", "Docker"],
            Locations: ["Remote", "New York"],
            RemotePreferred: true,
            NoticePeriod: "30 days",
            ExpectedSalary: "$160,000",
            EmploymentHistoryJson: "[]",
            EducationJson: "[]",
            PreferredWorkModes: ["Remote"],
            PreferredJobTitles: ["Senior .NET Engineer"],
            EmploymentTypes: ["Full-time"]));

        Guid goodJobId;
        Guid weakJobId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var good = new JobPosting
            {
                ExternalId = "match:good",
                Source = "greenhouse",
                Company = "GoodCo",
                Title = "Senior .NET Engineer",
                Location = "Remote",
                Url = "https://example.com/good",
                Description = "C#, .NET, ASP.NET Core, PostgreSQL, Docker. Nice to have: Kubernetes. 5+ years.",
                IsRemote = true,
                WorkMode = "Remote",
                EmploymentType = "Full-time",
                ExperienceLevel = "Senior",
                MinYearsExperience = 5,
                CompensationText = "$165,000 - $185,000",
                Skills = ["C#", ".NET", "ASP.NET Core", "PostgreSQL"],
                PreferredSkills = ["Docker", "Kubernetes"]
            };
            var weak = new JobPosting
            {
                ExternalId = "match:weak",
                Source = "lever",
                Company = "WeakCo",
                Title = "Frontend iOS Designer",
                Location = "Berlin, Germany",
                Url = "https://example.com/weak",
                Description = "Swift, Figma, Objective-C. Onsite only. Contract.",
                IsRemote = false,
                WorkMode = "Onsite",
                EmploymentType = "Contract",
                ExperienceLevel = "Staff/Lead",
                MinYearsExperience = 10,
                Skills = ["Swift", "Figma"]
            };
            db.JobPostings.AddRange(good, weak);
            await db.SaveChangesAsync();
            goodJobId = good.Id;
            weakJobId = weak.Id;
        }

        var matches = await client.GetFromJsonAsync<List<JobMatchResult>>("/api/v1/jobs/matches");
        Assert.NotNull(matches);
        Assert.Equal(2, matches.Count);
        Assert.Equal(goodJobId, matches[0].Job.Id);
        Assert.True(matches[0].Score > matches[1].Score);
        Assert.DoesNotContain("probability", matches[0].Explanation.Replace("not a hiring probability", "", StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(matches[0].Breakdown);

        // Save good job and dismiss weak job
        var saveRes = await client.PostAsync($"/api/v1/jobs/{goodJobId}/save", null);
        Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);

        var dismissRes = await client.PostAsJsonAsync($"/api/v1/jobs/{weakJobId}/dismiss", new DismissJobRequest("Not my stack"));
        Assert.Equal(HttpStatusCode.OK, dismissRes.StatusCode);

        // Dismissed job excluded by default
        var filteredMatches = await client.GetFromJsonAsync<List<JobMatchResult>>("/api/v1/jobs/matches");
        Assert.NotNull(filteredMatches);
        Assert.Single(filteredMatches);
        Assert.Equal(goodJobId, filteredMatches[0].Job.Id);

        // Restoring brings it back
        var restoreRes = await client.PostAsync($"/api/v1/jobs/{weakJobId}/restore", null);
        Assert.Equal(HttpStatusCode.OK, restoreRes.StatusCode);

        var restoredMatches = await client.GetFromJsonAsync<List<JobMatchResult>>("/api/v1/jobs/matches");
        Assert.Equal(2, restoredMatches!.Count);
    }

    [Fact]
    public async Task India_aggregators_use_candidate_profile_keywords_and_server_side_credentials()
    {
        var jobsHandler = new DelegatingStubHttpMessageHandler((request, _) =>
        {
            var url = request.RequestUri?.ToString() ?? "";
            if (url.Contains("api.adzuna.com/v1/api/jobs/in/search/1", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(JsonResponse(new
                {
                    results = new[]
                    {
                        new
                        {
                            id = "adz-101",
                            title = "Senior .NET Engineer",
                            redirect_url = "https://www.adzuna.in/details/adz-101",
                            description = "C#, .NET, ASP.NET Core and PostgreSQL. 6 years experience.",
                            company = new { display_name = "Example India Tech" },
                            location = new { display_name = "Bengaluru, India" },
                            salary_min = 1_800_000,
                            salary_max = 2_400_000,
                            contract_type = "permanent",
                            contract_time = "full_time",
                            category = new { label = "IT Jobs" }
                        }
                    }
                }));
            }

            if (url.Contains("in.jooble.org/api/", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                return Task.FromResult(JsonResponse(new
                {
                    jobs = new[]
                    {
                        new
                        {
                            id = "jooble-202",
                            title = "Backend .NET Developer",
                            company = "Jooble Example Employer",
                            location = "Pune, India",
                            link = "https://employer.example/jobs/jooble-202",
                            snippet = "Build ASP.NET Core services using C#, PostgreSQL and Docker.",
                            salary = "₹18,00,000 - ₹24,00,000",
                            type = "Full-time",
                            source = "employer.example"
                        }
                    }
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var config = new Dictionary<string, string?>
        {
            ["ADZUNA_APP_ID"] = "test-app-id",
            ["ADZUNA_APP_KEY"] = "test-app-key",
            ["JOOBLE_API_KEY"] = "test-jooble-key"
        };
        using var factory = new ApplyMateApiFactory(configOverrides: config, jobsHandler: jobsHandler);
        using var client = factory.CreateClient();

        var profileResponse = await client.PutAsJsonAsync("/api/v1/candidate/profile", new CandidateProfileRequest(
            FullName: "India Candidate",
            Email: "candidate@example.com",
            Phone: "",
            Headline: "Senior .NET Backend Engineer",
            Summary: "Experienced backend engineer",
            YearsExperience: 7,
            Skills: ["C#", ".NET", "ASP.NET Core", "PostgreSQL"],
            Locations: ["India", "Pune"],
            RemotePreferred: true,
            NoticePeriod: "30 days",
            ExpectedSalary: "₹24 LPA",
            EmploymentHistoryJson: "[]",
            EducationJson: "[]",
            PreferredJobTitles: ["Senior .NET Engineer"]));
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);

        var response = await client.PostAsJsonAsync("/api/v1/jobs/discover", new JobDiscoveryRequest(
            GreenhouseBoards: [],
            LeverBoards: [],
            IncludeAdzuna: true,
            IncludeJooble: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(2, result.RootElement.GetProperty("added").GetInt32());
        Assert.Equal("Completed", result.RootElement.GetProperty("status").GetString());

        var adzunaRequest = jobsHandler.Requests.Single(r => r.RequestUri?.Host == "api.adzuna.com");
        var adzunaQuery = Uri.UnescapeDataString(adzunaRequest.RequestUri!.Query);
        Assert.Contains("what=Senior .NET Engineer", adzunaQuery, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("where=India", adzunaQuery, StringComparison.OrdinalIgnoreCase);

        var joobleIndex = jobsHandler.Requests.FindIndex(r => r.RequestUri?.Host == "in.jooble.org");
        Assert.True(joobleIndex >= 0);
        using var jooblePayload = JsonDocument.Parse(jobsHandler.RequestBodies[joobleIndex]!);
        Assert.Contains("Senior .NET Engineer", jooblePayload.RootElement.GetProperty("keywords").GetString());
        Assert.Equal("India", jooblePayload.RootElement.GetProperty("location").GetString());

        var savedJobs = await client.GetFromJsonAsync<List<JobPosting>>("/api/v1/jobs?pageSize=20");
        Assert.NotNull(savedJobs);
        Assert.Equal(2, savedJobs.Count);
        Assert.All(savedJobs, job => Assert.Equal("Job aggregator", job.SourceType));
        Assert.All(savedJobs, job => Assert.Contains("verified", job.SourceTrustNote, StringComparison.OrdinalIgnoreCase));
    }

    private static HttpResponseMessage JsonResponse(object payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
}

internal static class HttpRequestTestExtensions
{
    public static string RequestMessageUriOrFallback(this HttpRequestMessage req) =>
        req.RequestUri?.ToString() ?? "";
}
