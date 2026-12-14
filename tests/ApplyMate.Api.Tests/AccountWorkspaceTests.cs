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
    [Fact]
    public async Task Password_change_rotates_current_session_and_revokes_other_sessions_and_extension_keys()
    {
        using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
        {
            ["Security:RequireAuthentication"] = "true",
            ["APPLYMATE_EXTENSION_ID"] = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
        });
        using var primaryDevice = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        using var secondaryDevice = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        primaryDevice.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
        secondaryDevice.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");

        const string oldPassword = "Candidate-old-password-2026";
        const string newPassword = "Candidate-new-password-2027";
        var register = await primaryDevice.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Password Candidate", "password@example.com", oldPassword));
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        var secondaryLogin = await secondaryDevice.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest("password@example.com", oldPassword));
        Assert.Equal(HttpStatusCode.OK, secondaryLogin.StatusCode);

        var keyResponse = await primaryDevice.PostAsync("/api/v1/auth/extension-key", null);
        Assert.Equal(HttpStatusCode.OK, keyResponse.StatusCode);
        var keyPayload = await keyResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var oldExtensionKey = keyPayload.GetProperty("apiKey").GetString();
        Assert.False(string.IsNullOrWhiteSpace(oldExtensionKey));

        var wrongPassword = await primaryDevice.PostAsJsonAsync("/api/v1/auth/password/change",
            new ChangePasswordRequest("incorrect-current-password", newPassword));
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);

        var change = await primaryDevice.PostAsJsonAsync("/api/v1/auth/password/change",
            new ChangePasswordRequest(oldPassword, newPassword));
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        // The browser performing the change receives a replacement cookie and stays signed in.
        var currentSession = await primaryDevice.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.OK, currentSession.StatusCode);

        // Previously issued browser cookies use the old password-derived auth version.
        var staleSession = await secondaryDevice.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, staleSession.StatusCode);

        using var extensionClient = factory.CreateClient();
        extensionClient.DefaultRequestHeaders.Add("Origin", "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        extensionClient.DefaultRequestHeaders.Add("X-ApplyMate-Key", oldExtensionKey);
        var staleExtension = await extensionClient.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, staleExtension.StatusCode);

        using var oldLoginClient = factory.CreateClient();
        var oldLogin = await oldLoginClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest("password@example.com", oldPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        using var newLoginClient = factory.CreateClient();
        newLoginClient.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
        var newLogin = await newLoginClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginAccountRequest("password@example.com", newPassword));
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task Password_change_rejects_unauthenticated_requests_and_short_passwords()
    {
        using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
        {
            ["Security:RequireAuthentication"] = "true"
        });
        using var anonymous = factory.CreateClient();
        var unauthenticated = await anonymous.PostAsJsonAsync("/api/v1/auth/password/change",
            new ChangePasswordRequest("current-password", "a-new-password-long-enough"));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        using var authenticated = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        authenticated.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
        var register = await authenticated.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Short Password Candidate", "short@example.com", "Candidate-old-password-2026"));
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        var shortPassword = await authenticated.PostAsJsonAsync("/api/v1/auth/password/change",
            new ChangePasswordRequest("Candidate-old-password-2026", "short"));
        Assert.Equal(HttpStatusCode.BadRequest, shortPassword.StatusCode);
    }

}
