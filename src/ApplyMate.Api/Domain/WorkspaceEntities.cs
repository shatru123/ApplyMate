using System.Text.Json.Serialization;

namespace ApplyMate.Api;

public interface IWorkspaceOwned
{
    Guid WorkspaceId { get; set; }
}

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "My Workspace";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class UserAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [JsonIgnore]
    public Guid WorkspaceId { get; set; }
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string? ExtensionApiKeyHash { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; set; }
}

public sealed record RegisterAccountRequest(string FullName, string Email, string Password);
public sealed record LoginAccountRequest(string Email, string Password);
public sealed record CurrentAccountResponse(Guid UserId, Guid WorkspaceId, string Email, string FullName, DateTime CreatedAtUtc);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record DeleteAccountRequest(string CurrentPassword, string ConfirmationPhrase);
