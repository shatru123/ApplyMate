using System.Text.Json;

namespace ApplyMate.Api;

public static class DataManagementEndpoints
{
    public static IEndpointRouteBuilder MapDataManagementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/settings", async (
            DataManagementService service,
            CancellationToken ct) =>
        {
            var settings = await service.GetSettingsAsync(ct);
            return Results.Ok(settings);
        });

        app.MapPut("/api/v1/settings", async (
            UpdateWorkspaceSettingsRequest request,
            DataManagementService service,
            CancellationToken ct) =>
        {
            var updated = await service.UpdateSettingsAsync(request, ct);
            return Results.Ok(updated);
        });

        app.MapGet("/api/v1/data/export", async (
            DataManagementService service,
            CancellationToken ct) =>
        {
            var export = await service.ExportWorkspaceBackupFileAsync(ct);
            return Results.File(export.Bytes, export.ContentType, export.FileName);
        });

        app.MapPost("/api/v1/data/import", async (
            JsonElement backupRoot,
            DataManagementService service,
            CancellationToken ct) =>
        {
            var result = await service.ImportWorkspaceBackupAsync(backupRoot, ct);
            return Results.Ok(result);
        });

        app.MapPost("/api/v1/data/retention-cleanup", async (
            DataManagementService service,
            CancellationToken ct) =>
        {
            var result = await service.RunRetentionCleanupAsync(ct);
            return Results.Ok(result);
        });

        app.MapPost("/api/v1/data/reset", async (
            ConfirmResetRequest request,
            DataManagementService service,
            CancellationToken ct) =>
        {
            var result = await service.ResetWorkspaceAsync(request, ct);
            return Results.Ok(result);
        });

        return app;
    }
}
