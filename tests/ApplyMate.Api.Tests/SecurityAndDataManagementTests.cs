using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class SecurityAndDataManagementTests
{
    [Fact]
    public async Task Workspace_api_key_authentication_protects_api_routes_while_keeping_health_available()
    {
        using var factory = new ApplyMateApiFactory(new Dictionary<string, string?>
        {
            ["Security:ApiKey"] = "local-secret-workspace-key"
        });
        using var client = factory.CreateClient();

        // Health endpoint remains reachable for container readiness probes
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        // Security headers & correlation IDs present
        Assert.Equal("nosniff", health.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", health.Headers.GetValues("X-Frame-Options").Single());
        Assert.True(health.Headers.Contains("X-Correlation-Id"));
        Assert.Equal("1.0", health.Headers.GetValues("X-Api-Version").Single());

        // Missing key -> 401
        var unauth = await client.GetAsync("/api/v1/candidate/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Wrong key -> 401
        using var badReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/candidate/profile");
        badReq.Headers.Add("X-ApplyMate-Key", "wrong-key");
        var badRes = await client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badRes.StatusCode);

        // Correct X-ApplyMate-Key -> 200
        using var okReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/candidate/profile");
        okReq.Headers.Add("X-ApplyMate-Key", "local-secret-workspace-key");
        var okRes = await client.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);

        // Correct Bearer token -> 200
        using var bearerReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/security");
        bearerReq.Headers.Add("Authorization", "Bearer local-secret-workspace-key");
        var bearerRes = await client.SendAsync(bearerReq);
        Assert.Equal(HttpStatusCode.OK, bearerRes.StatusCode);
        var secJson = await bearerRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("local-secret-workspace-key", secJson);
        Assert.Contains("true", secJson);
    }

    [Fact]
    public async Task Extension_api_requires_exact_origin_allowlist_and_workspace_key()
    {
        var extensionId = new string('a', 32);
        using (var noKeyFactory = new ApplyMateApiFactory(new Dictionary<string, string?>
        {
            ["APPLYMATE_EXTENSION_ID"] = extensionId
        }))
        using (var noKeyClient = noKeyFactory.CreateClient())
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/candidate/profile");
            request.Headers.Add("Origin", $"chrome-extension://{extensionId}");
            var response = await noKeyClient.SendAsync(request);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }

        using (var keyedFactory = new ApplyMateApiFactory(new Dictionary<string, string?>
        {
            ["APPLYMATE_EXTENSION_ID"] = extensionId,
            ["Security:ApiKey"] = "extension-workspace-secret"
        }))
        using (var keyedClient = keyedFactory.CreateClient())
        {
            using var allowedPreflight = new HttpRequestMessage(HttpMethod.Options, "/api/v1/candidate/profile");
            allowedPreflight.Headers.Add("Origin", $"chrome-extension://{extensionId}");
            allowedPreflight.Headers.Add("Access-Control-Request-Method", "GET");
            allowedPreflight.Headers.Add("Access-Control-Request-Headers", "x-applymate-key");
            var preflightResponse = await keyedClient.SendAsync(allowedPreflight);
            Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
            Assert.Equal($"chrome-extension://{extensionId}",
                preflightResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());

            using var allowedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/candidate/profile");
            allowedRequest.Headers.Add("Origin", $"chrome-extension://{extensionId}");
            allowedRequest.Headers.Add("X-ApplyMate-Key", "extension-workspace-secret");
            var allowedResponse = await keyedClient.SendAsync(allowedRequest);
            Assert.Equal(HttpStatusCode.OK, allowedResponse.StatusCode);

            // The dashboard keeps working when the extension secret is enabled.
            using var webRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/candidate/profile");
            webRequest.Headers.Add("Origin", "http://localhost:3000");
            var webResponse = await keyedClient.SendAsync(webRequest);
            Assert.Equal(HttpStatusCode.OK, webResponse.StatusCode);

            using var deniedRequest = new HttpRequestMessage(HttpMethod.Options, "/api/v1/candidate/profile");
            deniedRequest.Headers.Add("Origin", $"chrome-extension://{new string('b', 32)}");
            deniedRequest.Headers.Add("Access-Control-Request-Method", "GET");
            var deniedResponse = await keyedClient.SendAsync(deniedRequest);
            Assert.False(deniedResponse.Headers.Contains("Access-Control-Allow-Origin"));
        }
    }

    [Fact]
    public void Path_traversal_guard_rejects_escape_paths()
    {
        var root = Path.Combine(Path.GetTempPath(), "applymate_guard_root");
        var validPath = Path.Combine(root, "abc.pdf");
        Assert.StartsWith(Path.GetFullPath(root), ValidationHelpers.EnsureSafePathInsideRoot(root, validPath));

        Assert.Throws<InvalidOperationException>(() =>
            ValidationHelpers.EnsureSafePathInsideRoot(root, Path.Combine(root, "..", "secrets.txt")));
    }

    [Fact]
    public async Task Backup_export_import_settings_and_confirmed_reset_work_end_to_end()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"applymate_data_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var factory = new ApplyMateApiFactory(new Dictionary<string, string?>
            {
                ["Storage:ResumePath"] = tempRoot
            });
            using var client = factory.CreateClient();

            // Configure profile + settings
            await client.PutAsJsonAsync("/api/v1/candidate/profile", new CandidateProfileRequest(
                "Backup User", "backup@example.com", "+15557776666", "Backend Lead",
                "Verified summary", 8, ["C#", "PostgreSQL"], ["Remote"], true, "30 days", null, "[]", "[]"));

            var settingsUpdate = await client.PutAsJsonAsync("/api/v1/settings", new UpdateWorkspaceSettingsRequest(
                new MatchingPreferencesDto(50, 10, 15, 10, 5, 5, 5, 20),
                null, 90, 14, true));
            Assert.Equal(HttpStatusCode.OK, settingsUpdate.StatusCode);

            // Export backup
            var exportRes = await client.GetAsync("/api/v1/data/export");
            Assert.Equal(HttpStatusCode.OK, exportRes.StatusCode);
            var backupBytes = await exportRes.Content.ReadAsByteArrayAsync();
            var backupJson = JsonDocument.Parse(backupBytes);
            Assert.Equal("1.1", backupJson.RootElement.GetProperty("schemaVersion").GetString());
            Assert.DoesNotContain("StoragePath", await exportRes.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

            // Reset rejects wrong phrase
            var badReset = await client.PostAsJsonAsync("/api/v1/data/reset", new ConfirmResetRequest(true, "wrong phrase"));
            Assert.Equal(HttpStatusCode.BadRequest, badReset.StatusCode);

            // Confirmed reset wipes profile
            var resetRes = await client.PostAsJsonAsync("/api/v1/data/reset", new ConfirmResetRequest(true, "DELETE ALL LOCAL DATA"));
            Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);

            var wipedProfile = await client.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
            Assert.Equal("", wipedProfile!.FullName);

            // Import backup restores profile & settings
            var importRes = await client.PostAsJsonAsync("/api/v1/data/import", backupJson.RootElement);
            Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);

            var restoredProfile = await client.GetFromJsonAsync<CandidateProfileResponse>("/api/v1/candidate/profile");
            Assert.Equal("Backup User", restoredProfile!.FullName);
            Assert.Contains("PostgreSQL", restoredProfile.Skills);

            var retentionRes = await client.PostAsync("/api/v1/data/retention-cleanup", null);
            Assert.Equal(HttpStatusCode.OK, retentionRes.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
