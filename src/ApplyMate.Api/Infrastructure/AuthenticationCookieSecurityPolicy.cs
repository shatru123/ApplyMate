using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace ApplyMate.Api;

public static class AuthenticationCookieSecurityPolicy
{
    public static CookieSecurePolicy Resolve(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment() || environment.IsEnvironment("Testing")
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
    }
}
