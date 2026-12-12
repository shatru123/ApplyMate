using System.Text.Json;

namespace ApplyMate.Api;

public static class ProfileEndpoints
{
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/candidate/profile", async (ProfileService profiles, CancellationToken ct) =>
            Results.Ok(await profiles.GetProfileAsync(ct)));

        app.MapPut("/api/v1/candidate/profile", async (
            CandidateProfileRequest request,
            ProfileService profiles,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await profiles.UpdateProfileAsync(request, ct));
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapGet("/api/v1/candidate/suggestions", async (ProfileService profiles, CancellationToken ct) =>
            Results.Ok(await profiles.GetSuggestionsAsync(ct)));

        app.MapPost("/api/v1/candidate/suggestions/{id:guid}/review", async (
            Guid id,
            ReviewSuggestionRequest request,
            ProfileService profiles,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await profiles.ReviewSuggestionAsync(id, request, ct));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return InvalidOperationProblem(httpContext, ex.Message);
            }
        });

        app.MapPost("/api/v1/candidate/profile/generate-summary", async (
            HttpContext httpContext,
            ProfileService profiles,
            AiAssistantService ai,
            CancellationToken ct) =>
        {
            GenerateProfileSummaryRequest request;
            if (httpContext.Request.ContentLength is > 0 || httpContext.Request.Headers.TransferEncoding.Count > 0)
            {
                try
                {
                    request = await httpContext.Request.ReadFromJsonAsync<GenerateProfileSummaryRequest>(ct)
                        ?? new GenerateProfileSummaryRequest();
                }
                catch (JsonException)
                {
                    return ErrorProblem(httpContext, StatusCodes.Status400BadRequest, "INVALID_JSON", "The request body contains invalid JSON.");
                }
            }
            else
            {
                request = new GenerateProfileSummaryRequest();
            }

            try
            {
                return Results.Ok(await profiles.GenerateProfileSummarySuggestionAsync(request, ai, ct));
            }
            catch (GeminiApiException gex)
            {
                return EndpointErrorResults.FromGeminiException(httpContext, gex);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        return app;
    }

    private static IResult NotFoundProblem(HttpContext httpContext, string message) =>
        ErrorProblem(httpContext, StatusCodes.Status404NotFound, "NOT_FOUND", message);

    private static IResult InvalidOperationProblem(HttpContext httpContext, string message) =>
        ErrorProblem(httpContext, StatusCodes.Status400BadRequest, "INVALID_OPERATION", message);

    private static IResult ErrorProblem(HttpContext httpContext, int statusCode, string code, string message)
    {
        var correlationId = httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString()
            ?? httpContext.TraceIdentifier;
        return Results.Json(new ApiErrorResponse(message, code, correlationId), statusCode: statusCode);
    }
}
