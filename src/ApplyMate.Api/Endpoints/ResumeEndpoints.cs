using Microsoft.AspNetCore.Mvc;

namespace ApplyMate.Api;

public static class ResumeEndpoints
{
    public static IEndpointRouteBuilder MapResumeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/resumes", async (ResumeService resumes, CancellationToken ct) =>
            Results.Ok(await resumes.GetResumesAsync(ct)));

        app.MapGet("/api/v1/resumes/{id:guid}", async (
            Guid id,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await resumes.GetResumeAsync(id, ct));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
        });

        app.MapGet("/api/v1/resumes/{id:guid}/download", async (
            Guid id,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var file = await resumes.DownloadResumeAsync(id, ct);
                return Results.File(file.Bytes, file.ContentType, file.FileName);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapPost("/api/v1/resumes", async (
            HttpContext httpContext,
            [FromQuery] string? versionLabel,
            [FromQuery] string? targetRole,
            [FromQuery] bool? applyToProfile,
            [FromQuery] bool? makePrimary,
            ResumeService resumes,
            CancellationToken ct) =>
        {
            if (!httpContext.Request.HasFormContentType)
            {
                return ValidationHelpers.ValidationProblem(
                    httpContext,
                    "Request must use multipart/form-data and include a PDF or DOCX resume file.");
            }

            IFormCollection form;
            try
            {
                form = await httpContext.Request.ReadFormAsync(ct);
            }
            catch (InvalidDataException)
            {
                return ValidationHelpers.ValidationProblem(
                    httpContext,
                    "Uploaded form payload is malformed or exceeds allowed request limits.");
            }
            catch (BadHttpRequestException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }

            try
            {
                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                var effectiveVersionLabel = !string.IsNullOrWhiteSpace(versionLabel)
                    ? versionLabel
                    : form["versionLabel"].FirstOrDefault();
                var effectiveTargetRole = !string.IsNullOrWhiteSpace(targetRole)
                    ? targetRole
                    : form["targetRole"].FirstOrDefault();
                var effectiveApplyToProfile = applyToProfile
                    ?? ParseOptionalFormBool(form["applyToProfile"].FirstOrDefault(), "applyToProfile")
                    ?? false;
                var effectiveMakePrimary = makePrimary
                    ?? ParseOptionalFormBool(form["makePrimary"].FirstOrDefault(), "makePrimary");

                var result = await resumes.UploadResumeAsync(
                    file,
                    effectiveVersionLabel,
                    effectiveTargetRole,
                    effectiveApplyToProfile,
                    effectiveMakePrimary,
                    ct);

                return Results.Ok(result);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        }).DisableAntiforgery();

        app.MapPatch("/api/v1/resumes/{id:guid}", async (
            Guid id,
            UpdateResumeMetadataRequest request,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await resumes.UpdateMetadataAsync(id, request, ct));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapPost("/api/v1/resumes/{id:guid}/reparse", async (
            Guid id,
            [FromQuery] bool? applyToProfile,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await resumes.ReparseResumeAsync(id, applyToProfile ?? false, ct));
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
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapDelete("/api/v1/resumes/{id:guid}", async (
            Guid id,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                await resumes.DeleteResumeAsync(id, ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapGet("/api/v1/resumes/tailored", async (
            [FromQuery] Guid? jobPostingId,
            ResumeService resumes,
            CancellationToken ct) =>
            Results.Ok(await resumes.GetTailoredResumesAsync(jobPostingId, ct)));

        app.MapGet("/api/v1/resumes/tailored/{id:guid}", async (
            Guid id,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await resumes.GetTailoredResumeAsync(id, ct));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
        });

        app.MapPost("/api/v1/resumes/tailored", async (
            CreateTailoredResumeRequest request,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var tailored = await resumes.CreateTailoredResumeAsync(request, ct);
                return Results.Created($"/api/v1/resumes/tailored/{tailored.Id}", tailored);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapPut("/api/v1/resumes/tailored/{id:guid}", async (
            Guid id,
            UpdateTailoredResumeRequest request,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await resumes.UpdateTailoredResumeAsync(id, request, ct));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        app.MapDelete("/api/v1/resumes/tailored/{id:guid}", async (
            Guid id,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                await resumes.DeleteTailoredResumeAsync(id, ct);
                return Results.NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
        });

        app.MapGet("/api/v1/resumes/tailored/{id:guid}/export", async (
            Guid id,
            [FromQuery] string? format,
            ResumeService resumes,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var exported = await resumes.ExportTailoredResumeAsync(id, format, ct);
                return Results.File(exported.Bytes, exported.ContentType, exported.FileName);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFoundProblem(httpContext, ex.Message);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
        });

        return app;
    }

    private static bool? ParseOptionalFormBool(string? raw, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        if (bool.TryParse(raw.Trim(), out var parsed))
            return parsed;
        throw new ArgumentException($"Form field '{fieldName}' must be 'true' or 'false'.");
    }

    private static IResult NotFoundProblem(HttpContext httpContext, string message)
    {
        var correlationId = httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString()
            ?? httpContext.TraceIdentifier;
        return Results.Json(new ApiErrorResponse(message, "NOT_FOUND", correlationId), statusCode: StatusCodes.Status404NotFound);
    }
}
