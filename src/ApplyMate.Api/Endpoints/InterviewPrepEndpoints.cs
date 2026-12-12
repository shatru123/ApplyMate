namespace ApplyMate.Api;

public static class InterviewPrepEndpoints
{
    public static IEndpointRouteBuilder MapInterviewPrepEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/interview-prep", async (
            Guid? applicationId,
            Guid? jobPostingId,
            string? category,
            InterviewPrepService service,
            CancellationToken ct) =>
        {
            var items = await service.ListAsync(applicationId, jobPostingId, category, ct);
            return Results.Ok(items);
        });

        app.MapPost("/api/v1/interview-prep/generate", async (
            GenerateInterviewPrepRequest request,
            InterviewPrepService service,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var result = await service.GenerateAsync(request, ai, gemini, ct);
                return Results.Ok(new
                {
                    items = result.Items,
                    source = result.Source,
                    count = result.Items.Count
                });
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        app.MapPost("/api/v1/interview-prep", async (
            CreateInterviewPrepItemRequest request,
            InterviewPrepService service,
            CancellationToken ct) =>
        {
            var created = await service.CreateAsync(request, ct);
            return Results.Created($"/api/v1/interview-prep/{created.Id}", created);
        });

        app.MapPut("/api/v1/interview-prep/{id:guid}", async (
            Guid id,
            UpdateInterviewPrepItemRequest request,
            InterviewPrepService service,
            CancellationToken ct) =>
        {
            var updated = await service.UpdateAsync(id, request, ct);
            return Results.Ok(updated);
        });

        app.MapDelete("/api/v1/interview-prep/{id:guid}", async (
            Guid id,
            InterviewPrepService service,
            CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        });

        app.MapPost("/api/v1/interview-prep/{id:guid}/evaluate", async (
            Guid id,
            EvaluateInterviewAnswerRequest request,
            InterviewPrepService service,
            AiAssistantService ai,
            GeminiApiClient gemini,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var result = await service.EvaluateAnswerAsync(id, request, ai, gemini, ct);
                return Results.Ok(result);
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
        });

        return app;
    }
}
