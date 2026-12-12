using Xunit;
using System.Net;
using System.Net.Http.Json;
using ApplyMate.Api;
using Microsoft.Extensions.DependencyInjection;

namespace ApplyMate.Api.Tests;

public sealed class ApiSmokeTests(ApplyMateApiFactory factory) : IClassFixture<ApplyMateApiFactory>
{
    [Fact]
    public async Task Health_reports_database_available()
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Contains("healthy", payload);
    }

    [Fact]
    public async Task Candidate_profile_can_be_updated_and_read_back()
    {
        using var client = factory.CreateClient();
        var request = new CandidateProfileRequest(
            "Test Candidate", "test@example.com", "+911234567890", "Senior .NET Engineer",
            "Backend engineer profile", 7, ["C#", ".NET", "PostgreSQL"], ["Remote"],
            true, "60 days", null, "[]", "[]");
        var put = await client.PutAsJsonAsync("/api/v1/candidate/profile", request);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var profile = await client.GetFromJsonAsync<CandidateProfile>("/api/v1/candidate/profile");
        Assert.NotNull(profile);
        Assert.Equal("Test Candidate", profile.FullName);
        Assert.Contains(".NET", profile.Skills);
    }

    [Fact]
    public async Task Resume_upload_rejects_unsupported_extension()
    {
        using var client = factory.CreateClient();
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent("not a resume"u8.ToArray());
        form.Add(file, "file", "resume.txt");
        var response = await client.PostAsync("/api/v1/resumes", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Application_creation_is_duplicate_safe()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = new JobPosting
        {
            ExternalId = "test:applymate-001", Source = "test", Company = "Example Co",
            Title = "Senior .NET Engineer", Location = "Remote", Url = "https://example.com/jobs/1",
            Skills = ["C#", ".NET"]
        };
        db.JobPostings.Add(job);
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        var payload = new CreateApplicationRequest(job.Id, null, "Review before submission", "");
        var first = await client.PostAsJsonAsync("/api/v1/applications", payload);
        var duplicate = await client.PostAsJsonAsync("/api/v1/applications", payload);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }
    [Fact]
    public async Task Local_chrome_extension_origin_is_allowed_by_cors()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/health");
        const string origin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop";
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(origin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

}
