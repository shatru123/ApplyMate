using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace ApplyMate.Api.Tests;

public sealed class AuthenticationCookieSecurityPolicyTests
{
    [Theory]
    [InlineData("Development", CookieSecurePolicy.SameAsRequest)]
    [InlineData("Testing", CookieSecurePolicy.SameAsRequest)]
    [InlineData("Staging", CookieSecurePolicy.Always)]
    [InlineData("Production", CookieSecurePolicy.Always)]
    public void Resolve_uses_secure_cookies_outside_development_and_testing(
        string environmentName,
        CookieSecurePolicy expected)
    {
        var environment = new TestHostEnvironment(environmentName);

        Assert.Equal(expected, AuthenticationCookieSecurityPolicy.Resolve(environment));
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "ApplyMate.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
