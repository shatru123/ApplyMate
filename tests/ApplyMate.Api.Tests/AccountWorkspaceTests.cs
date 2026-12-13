using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class AccountWorkspaceTests
{
    [Fact]
    public void Password_hashes_are_salted_and_verified_without_plaintext_storage()
    {
        const string password = "A-long-candidate-password-2026";
        var first = AccountService.HashPassword(password);
        var second = AccountService.HashPassword(password);

        Assert.NotEqual(first, second);
        Assert.StartsWith("pbkdf2-sha256$", first, StringComparison.Ordinal);
        Assert.True(AccountService.VerifyPassword(password, first));
        Assert.False(AccountService.VerifyPassword("a-different-password", first));
        Assert.False(AccountService.VerifyPassword(password, "not-a-valid-hash"));
    }

    [Fact]
    public async Task Candidate_accounts_are_isolated_across_profiles_and_job_sources()
    {
        using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
        {
            ["Security:RequireAuthentication"] = "true",
            ["APPLYMATE_EXTENSION_ID"] = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
        });
        using var candidateA = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        using var candidateB = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        candidateA.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
        candidateB.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");

        var registerA = await candidateA.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Candidate Alpha", "alpha@example.com", "Alpha-secure-password-2026"));
        var registerABody = await registerA.Content.ReadAsStringAsync();
        Assert.True(registerA.StatusCode == HttpStatusCode.Created, $"{registerA.StatusCode}: {registerABody}");

        var profileA = new CandidateProfileRequest(
            FullName: "Candidate Alpha",
            Email: "alpha@example.com",
            Phone: "",
            Headline: "Senior .NET Engineer",
            Summary: "Backend engineer",
            YearsExperience: 7,
            Skills: ["C#", ".NET", "ASP.NET Core"],
            Locations: ["Pune", "India"],
            RemotePreferred: true,
            NoticePeriod: "30 days",
            ExpectedSalary: "₹25 LPA",
            EmploymentHistoryJson: "[]",
            EducationJson: "[]");
        var updateA = await candidateA.PutAsJsonAsync("/api/v1/candidate/profile", profileA);
        Assert.Equal(HttpStatusCode.OK, updateA.StatusCode);

        var addSourceA = await candidateA.PostAsJsonAsync("/api/v1/jobs/sources",
            new CreateJobSourceRequest("greenhouse", "candidate-alpha-board", "Alpha Employer"));
        Assert.Equal(HttpStatusCode.Created, addSourceA.StatusCode);

        var registerB = await candidateB.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Candidate Beta", "beta@example.com", "Beta-secure-password-2026"));
        Assert.Equal(HttpStatusCode.Created, registerB.StatusCode);

        var profileB = await candidateB.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
        Assert.NotNull(profileB);
        Assert.Equal("Candidate Beta", profileB.FullName);
        Assert.Empty(profileB.Skills);

        var sourcesB = await candidateB.GetFromJsonAsync<List<JobSource>>("/api/v1/jobs/sources");
        Assert.NotNull(sourcesB);
        Assert.Empty(sourcesB);

        var profileARead = await candidateA.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
        Assert.NotNull(profileARead);
        Assert.Equal("Candidate Alpha", profileARead.FullName);
        Assert.Contains("C#", profileARead.Skills);

        var sourcesA = await candidateA.GetFromJsonAsync<List<JobSource>>("/api/v1/jobs/sources");
        Assert.NotNull(sourcesA);
        Assert.Single(sourcesA);
        Assert.Equal("candidate-alpha-board", sourcesA[0].BoardSlug);

        var keyResponse = await candidateA.PostAsync("/api/v1/auth/extension-key", null);
        Assert.Equal(HttpStatusCode.OK, keyResponse.StatusCode);
        var keyPayload = await keyResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var extensionKey = keyPayload.GetProperty("apiKey").GetString();
        Assert.False(string.IsNullOrWhiteSpace(extensionKey));

        using var extensionClient = factory.CreateClient();
        extensionClient.DefaultRequestHeaders.Add("Origin", "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        extensionClient.DefaultRequestHeaders.Add("X-ApplyMate-Key", extensionKey);
        var extensionProfile = await extensionClient.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
        Assert.NotNull(extensionProfile);
        Assert.Equal("Candidate Alpha", extensionProfile.FullName);
    }

    [Fact]
    public async Task Authentication_required_rejects_anonymous_candidate_data_requests()
    {
        using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
        {
            ["Security:RequireAuthentication"] = "true"
        });
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
