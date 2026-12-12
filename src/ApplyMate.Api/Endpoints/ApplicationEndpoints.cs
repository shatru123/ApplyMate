namespace ApplyMate.Api;

public static class ApplicationEndpoints
{
    public static IEndpointRouteBuilder MapApplicationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/applications", async (
            string? stage,
            string? status,
            string? query,
            string? roleCategory,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var items = await service.ListAsync(stage ?? status, query, roleCategory, ct);
            return Results.Ok(items);
        });

        app.MapGet("/api/v1/applications/stages", async (
            ApplicationService service,
            CancellationToken ct) =>
        {
            var metadata = await service.GetStagesMetadataAsync(ct);
            return Results.Ok(metadata);
        });

        app.MapGet("/api/v1/applications/export", async (
            string? format,
            string? stage,
            string? query,
            string? roleCategory,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var items = await service.ListAsync(stage, query, roleCategory, ct);
            var export = service.ExportApplications(items, format ?? "json");
            return Results.File(export.Bytes, export.ContentType, export.FileName);
        });

        app.MapGet("/api/v1/applications/{id:guid}", async (
            Guid id,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var detail = await service.GetDetailAsync(id, ct);
            return Results.Ok(detail);
        });

        app.MapPost("/api/v1/applications", async (
            CreateApplicationRequest request,
            ApplicationService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var created = await service.CreateAsync(request, ct);
                return Results.Created($"/api/v1/applications/{created.Id}", created);
            }
            catch (DuplicateApplicationException ex)
            {
                return Results.Conflict(new ApiErrorResponse(
                    ex.Message,
                    "DUPLICATE_APPLICATION",
                    EndpointErrorResults.GetCorrelationId(httpContext)));
            }
        });

        app.MapPut("/api/v1/applications/{id:guid}", async (
            Guid id,
            UpdateApplicationRequest request,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var updated = await service.UpdateAsync(id, request, ct);
            return Results.Ok(updated);
        });

        app.MapDelete("/api/v1/applications/{id:guid}", async (
            Guid id,
            ApplicationService service,
            CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        });

        app.MapPost("/api/v1/applications/{id:guid}/tasks", async (
            Guid id,
            CreateFollowUpTaskRequest request,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var task = await service.AddTaskAsync(id, request, ct);
            return Results.Created($"/api/v1/applications/tasks/{task.Id}", task);
        });

        app.MapPut("/api/v1/applications/tasks/{taskId:guid}", async (
            Guid taskId,
            UpdateFollowUpTaskRequest request,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var updated = await service.UpdateTaskAsync(taskId, request, ct);
            return Results.Ok(updated);
        });

        app.MapDelete("/api/v1/applications/tasks/{taskId:guid}", async (
            Guid taskId,
            ApplicationService service,
            CancellationToken ct) =>
        {
            await service.DeleteTaskAsync(taskId, ct);
            return Results.NoContent();
        });

        app.MapPost("/api/v1/applications/{id:guid}/draft-cover-letter", async (
            Guid id,
            ApplicationService service,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var coverLetter = await service.DraftCoverLetterAsync(id, ai, gemini, ct);
                return Results.Ok(new { coverLetter });
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        app.MapPost("/api/v1/applications/{id:guid}/answers", async (
            Guid id,
            SaveApplicationAnswerRequest request,
            ApplicationService service,
            CancellationToken ct) =>
        {
            var result = await service.SaveScreeningAnswerAsync(id, request, ct);
            return Results.Ok(result);
        });

        return app;
    }
}
