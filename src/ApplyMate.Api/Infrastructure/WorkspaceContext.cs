namespace ApplyMate.Api;

/// <summary>Current data-isolation boundary for one candidate workspace.</summary>
public sealed class WorkspaceContext
{
    public static readonly Guid LocalWorkspaceId = Guid.Parse("a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01");
    public Guid WorkspaceId { get; private set; } = LocalWorkspaceId;

    public void UseWorkspace(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
            throw new ArgumentException("A valid workspace ID is required.", nameof(workspaceId));
        WorkspaceId = workspaceId;
    }
}
