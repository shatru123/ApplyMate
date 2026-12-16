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
        await VerifyRegisteredAccountAsync(factory, candidateA, "alpha@example.com");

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
        await VerifyRegisteredAccountAsync(factory, candidateB, "beta@example.com");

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
        await VerifyRegisteredAccountAsync(factory, primaryDevice, "password@example.com");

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
        await VerifyRegisteredAccountAsync(factory, authenticated, "short@example.com");

        var shortPassword = await authenticated.PostAsJsonAsync("/api/v1/auth/password/change",
            new ChangePasswordRequest("Candidate-old-password-2026", "short"));
        Assert.Equal(HttpStatusCode.BadRequest, shortPassword.StatusCode);
    }

    [Fact]
    public async Task Resetting_and_importing_preserve_other_workspaces_and_remap_ids()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"applymate_multiws_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
            {
                ["Security:RequireAuthentication"] = "true",
                ["Storage:ResumePath"] = tempRoot
            });

            using var clientA = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
            using var clientB = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
            clientA.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
            clientB.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");

            var regA = await clientA.PostAsJsonAsync("/api/v1/auth/register",
                new RegisterAccountRequest("Alpha User", "alpha-reset@example.com", "Alpha-Reset-Pass-2026!"));
            Assert.Equal(HttpStatusCode.Created, regA.StatusCode);
            await VerifyRegisteredAccountAsync(factory, clientA, "alpha-reset@example.com");

            var regB = await clientB.PostAsJsonAsync("/api/v1/auth/register",
                new RegisterAccountRequest("Beta User", "beta-reset@example.com", "Beta-Reset-Pass-2026!"));
            Assert.Equal(HttpStatusCode.Created, regB.StatusCode);
            await VerifyRegisteredAccountAsync(factory, clientB, "beta-reset@example.com");

            var pdfA = ProfileAndResumeTests.BuildSamplePdfBytes("Alpha User", "Skills: C#, PostgreSQL");
            using (var formA = new MultipartFormDataContent())
            {
                formA.Add(new ByteArrayContent(pdfA), "file", "alpha.pdf");
                var upA = await clientA.PostAsync("/api/v1/resumes", formA);
                Assert.Equal(HttpStatusCode.OK, upA.StatusCode);
            }

            var pdfB = ProfileAndResumeTests.BuildSamplePdfBytes("Beta User", "Skills: Python, FastAPI");
            using (var formB = new MultipartFormDataContent())
            {
                formB.Add(new ByteArrayContent(pdfB), "file", "beta.pdf");
                var upB = await clientB.PostAsync("/api/v1/resumes", formB);
                Assert.Equal(HttpStatusCode.OK, upB.StatusCode);
            }

            var backupRes = await clientA.GetAsync("/api/v1/data/export");
            Assert.Equal(HttpStatusCode.OK, backupRes.StatusCode);
            var backupJson = await backupRes.Content.ReadAsStringAsync();

            // Importing Candidate A's backup JSON into Candidate B must remap colliding IDs safely.
            using var importContent = new StringContent(backupJson, System.Text.Encoding.UTF8, "application/json");
            var importB = await clientB.PostAsync("/api/v1/data/import", importContent);
            Assert.Equal(HttpStatusCode.OK, importB.StatusCode);

            // Resetting Candidate A must not delete Candidate B's resume file on disk and must re-seed A cleanly.
            var resetA = await clientA.PostAsJsonAsync("/api/v1/data/reset", new ConfirmResetRequest(true, "DELETE ALL LOCAL DATA"));
            Assert.Equal(HttpStatusCode.OK, resetA.StatusCode);

            var resumesAfterResetA = await clientA.GetFromJsonAsync<List<ResumeSummaryDto>>("/api/v1/resumes");
            Assert.NotNull(resumesAfterResetA);
            Assert.Empty(resumesAfterResetA);

            var profileAfterResetA = await clientA.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
            Assert.NotNull(profileAfterResetA);
            Assert.Equal("", profileAfterResetA.FullName);

            var resumesB = await clientB.GetFromJsonAsync<List<ResumeSummaryDto>>("/api/v1/resumes");
            Assert.NotNull(resumesB);
            Assert.Equal(2, resumesB.Count);
            foreach (var r in resumesB)
            {
                var dl = await clientB.GetAsync($"/api/v1/resumes/{r.Id}/download");
                Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Delete_account_requires_password_and_confirmation_and_purges_workspace()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"applymate_delacct_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
            {
                ["Security:RequireAuthentication"] = "true",
                ["Storage:ResumePath"] = tempRoot
            });

            using var clientA = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
            using var clientB = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
            clientA.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");
            clientB.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");

            const string passA = "Delete-Account-Pass-2026!";
            var regA = await clientA.PostAsJsonAsync("/api/v1/auth/register",
                new RegisterAccountRequest("Delete Target", "delete-target@example.com", passA));
            Assert.Equal(HttpStatusCode.Created, regA.StatusCode);
            await VerifyRegisteredAccountAsync(factory, clientA, "delete-target@example.com");

            var regB = await clientB.PostAsJsonAsync("/api/v1/auth/register",
                new RegisterAccountRequest("Keep User", "keep-user@example.com", "Keep-Account-Pass-2026!"));
            Assert.Equal(HttpStatusCode.Created, regB.StatusCode);
            await VerifyRegisteredAccountAsync(factory, clientB, "keep-user@example.com");

            var pdfA = ProfileAndResumeTests.BuildSamplePdfBytes("Delete Target", "Skills: Go");
            using (var formA = new MultipartFormDataContent())
            {
                formA.Add(new ByteArrayContent(pdfA), "file", "target.pdf");
                Assert.Equal(HttpStatusCode.OK, (await clientA.PostAsync("/api/v1/resumes", formA)).StatusCode);
            }

            var pdfB = ProfileAndResumeTests.BuildSamplePdfBytes("Keep User", "Skills: Java");
            using (var formB = new MultipartFormDataContent())
            {
                formB.Add(new ByteArrayContent(pdfB), "file", "keep.pdf");
                Assert.Equal(HttpStatusCode.OK, (await clientB.PostAsync("/api/v1/resumes", formB)).StatusCode);
            }

            var badPhrase = await clientA.PostAsJsonAsync("/api/v1/auth/delete", new DeleteAccountRequest(passA, "NOPE"));
            Assert.Equal(HttpStatusCode.BadRequest, badPhrase.StatusCode);

            var badPass = await clientA.PostAsJsonAsync("/api/v1/auth/delete", new DeleteAccountRequest("wrong-password", "DELETE MY ACCOUNT"));
            Assert.Equal(HttpStatusCode.BadRequest, badPass.StatusCode);

            var okDelete = await clientA.PostAsJsonAsync("/api/v1/auth/delete", new DeleteAccountRequest(passA, "DELETE MY ACCOUNT"));
            Assert.Equal(HttpStatusCode.NoContent, okDelete.StatusCode);

            // Session must be invalidated and account login must fail.
            var afterDeleteProfile = await clientA.GetAsync("/api/v1/candidate/profile");
            Assert.Equal(HttpStatusCode.Unauthorized, afterDeleteProfile.StatusCode);

            var relogin = await clientA.PostAsJsonAsync("/api/v1/auth/login", new LoginAccountRequest("delete-target@example.com", passA));
            Assert.Equal(HttpStatusCode.Unauthorized, relogin.StatusCode);

            // Candidate B's data and file remain untouched.
            var remainingFiles = Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories);
            Assert.Single(remainingFiles);
            var resumesB = await clientB.GetFromJsonAsync<List<ResumeSummaryDto>>("/api/v1/resumes");
            Assert.Single(resumesB!);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task System_security_and_job_providers_report_configured_capabilities()
    {
        using var factory = new ApplyMateApiFactory(configOverrides: new Dictionary<string, string?>
        {
            ["Security:RequireAuthentication"] = "true",
            ["APPLYMATE_EXTENSION_ID"] = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            ["ADZUNA_APP_ID"] = "app-id",
            ["ADZUNA_APP_KEY"] = "app-key",
            ["JOB_DISCOVERY_ENABLED"] = "true",
            ["JOB_DISCOVERY_INTERVAL_MINUTES"] = "120"
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-ApplyMate-Request", "1");

        var reg = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterAccountRequest("Cap User", "caps@example.com", "Capabilities-Pass-2026!"));
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        await VerifyRegisteredAccountAsync(factory, client, "caps@example.com");

        var sec = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/system/security");
        Assert.True(sec.GetProperty("authenticationRequired").GetBoolean());
        Assert.True(sec.GetProperty("extensionCorsConfigured").GetBoolean());
        Assert.True(sec.GetProperty("jobDiscovery").GetProperty("automaticEnabled").GetBoolean());
        Assert.Equal(120, sec.GetProperty("jobDiscovery").GetProperty("intervalMinutes").GetInt32());
        Assert.True(sec.GetProperty("jobDiscovery").GetProperty("adzunaConfigured").GetBoolean());
        Assert.False(sec.GetProperty("jobDiscovery").GetProperty("joobleConfigured").GetBoolean());

        var providers = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/jobs/providers");
        Assert.True(providers.GetProperty("automaticDiscoveryEnabled").GetBoolean());
        var list = providers.GetProperty("providers").EnumerateArray().ToList();
        Assert.Equal(7, list.Count);
        Assert.True(list.First(p => p.GetProperty("key").GetString() == "adzuna").GetProperty("configured").GetBoolean());
        Assert.False(list.First(p => p.GetProperty("key").GetString() == "jooble").GetProperty("configured").GetBoolean());
    }
    private static async Task VerifyRegisteredAccountAsync(
        ApplyMateApiFactory factory,
        HttpClient client,
        string email)
    {
        var message = factory.EmailSender.Messages.Last(x =>
            string.Equals(x.Recipient, email, StringComparison.OrdinalIgnoreCase) &&
            x.Subject.Contains("Verify", StringComparison.OrdinalIgnoreCase));
        var match = System.Text.RegularExpressions.Regex.Match(
            message.TextBody,
            @"verifyEmail=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, $"Verification URL was not found in email for {email}.");

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/email/verify",
            new VerifyEmailRequest(match.Groups[1].Value));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Email verification failed for {email}: {response.StatusCode} {body}");
    }

}
