using System.Text.Json;

namespace ApplyMate.Api;

public static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/jobs").WithTags("Jobs");

        group.MapGet("/providers", (IConfiguration configuration, IHostEnvironment environment) =>
        {
            var autoEnabled = configuration.GetValue<bool?>("JOB_DISCOVERY_ENABLED")
                ?? !environment.IsEnvironment("Testing");
            var intervalMinutes = Math.Clamp(configuration.GetValue<int?>("JOB_DISCOVERY_INTERVAL_MINUTES") ?? 360, 15, 1440);
            var adzunaConfigured = !string.IsNullOrWhiteSpace(configuration["ADZUNA_APP_ID"]) &&
                                   !string.IsNullOrWhiteSpace(configuration["ADZUNA_APP_KEY"]);
            var joobleConfigured = !string.IsNullOrWhiteSpace(configuration["JOOBLE_API_KEY"]);

            return Results.Ok(new
            {
                automaticDiscoveryEnabled = autoEnabled,
                intervalMinutes,
                providers = new object[]
                {
                    new { key = "greenhouse", label = "Greenhouse", requiresSlug = true, configured = true, trustCategory = "Official ATS Board", hint = "Public company job board JSON API" },
                    new { key = "lever", label = "Lever", requiresSlug = true, configured = true, trustCategory = "Official ATS Board", hint = "Public company postings API" },
                    new { key = "ashby", label = "Ashby", requiresSlug = true, configured = true, trustCategory = "Official ATS Board", hint = "Public Ashby job board API" },
                    new { key = "smartrecruiters", label = "SmartRecruiters", requiresSlug = true, configured = true, trustCategory = "Official ATS Board", hint = "Public SmartRecruiters postings API" },
                    new { key = "remotive", label = "Remotive (Global Remote)", requiresSlug = false, configured = true, trustCategory = "Aggregator", hint = "Public remote job feed; verify employer origin manually" },
                    new { key = "adzuna", label = "Adzuna (India-wide)", requiresSlug = false, configured = adzunaConfigured, trustCategory = "India Aggregator", hint = adzunaConfigured ? "Configured with server ADZUNA_APP_ID & ADZUNA_APP_KEY" : "Requires ADZUNA_APP_ID and ADZUNA_APP_KEY in server environment" },
                    new { key = "jooble", label = "Jooble (India-wide)", requiresSlug = false, configured = joobleConfigured, trustCategory = "India Aggregator", hint = joobleConfigured ? "Configured with server JOOBLE_API_KEY" : "Requires JOOBLE_API_KEY in server environment" }
                }
            });
        });

        group.MapGet("/sources", async (JobDiscoveryService discovery, CancellationToken ct) =>
            Results.Ok(await discovery.GetSourcesAsync(ct)));

        group.MapPost("/sources", async (
            CreateJobSourceRequest request,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var created = await discovery.CreateSourceAsync(request, ct);
                return Results.Created($"/api/v1/jobs/sources/{created.Id}", created);
            }
            catch (ArgumentException ex)
            {
                return ValidationHelpers.ValidationProblem(httpContext, ex.Message);
            }
            catch (DuplicateJobSourceException ex)
            {
                return Results.Conflict(BuildError(httpContext, ex.Message, "DUPLICATE_JOB_SOURCE"));
            }
        });

        group.MapPut("/sources/{id:guid}", async (
            Guid id,
            UpdateJobSourceRequest request,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (request.DisplayName is not null && request.DisplayName.Trim().Length > 200)
                return ValidationHelpers.ValidationProblem(httpContext, "DisplayName must be 200 characters or fewer.");
            if (request.DefaultKeywords is not null && request.DefaultKeywords.Trim().Length > 300)
                return ValidationHelpers.ValidationProblem(httpContext, "DefaultKeywords must be 300 characters or fewer.");

            var updated = await discovery.UpdateSourceAsync(id, request, ct);
            return updated is null
                ? Results.NotFound(BuildError(httpContext, $"Job source '{id}' was not found.", "NOT_FOUND"))
                : Results.Ok(updated);
        });

        group.MapDelete("/sources/{id:guid}", async (
            Guid id,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var deleted = await discovery.DeleteSourceAsync(id, ct);
            return deleted
                ? Results.NoContent()
                : Results.NotFound(BuildError(httpContext, $"Job source '{id}' was not found.", "NOT_FOUND"));
        });

        group.MapPost("/discover", async (
            HttpContext httpContext,
            JobDiscoveryService discovery,
            CancellationToken ct) =>
        {
            var (ok, request, errorResult) = await TryReadOptionalBodyAsync<JobDiscoveryRequest>(httpContext, ct);
            if (!ok) return errorResult!;

            request ??= new JobDiscoveryRequest([], [], UseSavedSources: true);
            var summary = await discovery.RunDiscoveryAndPersistAsync(request, ct);

            return Results.Ok(new
            {
                runId = summary.Run.Id,
                status = summary.Run.Status,
                sourcesAttempted = summary.Run.SourcesAttempted,
                received = summary.Received,
                added = summary.Added,
                updated = summary.Updated,
                duplicatesSkipped = summary.DuplicatesSkipped,
                jobsMarkedStale = summary.JobsMarkedStale,
                totalStored = summary.TotalStored,
                reports = summary.Reports,
                jobs = summary.Jobs
            });
        });

        group.MapGet("/discovery-runs", async (
            int? limit,
            JobDiscoveryService discovery,
            CancellationToken ct) =>
        {
            var runs = await discovery.GetDiscoveryRunsAsync(limit ?? 20, ct);
            return Results.Ok(runs);
        });

        group.MapGet("", async (
            string? query,
            string? location,
            bool? remote,
            string? workMode,
            string? source,
            string? employmentType,
            string? experienceLevel,
            bool? saved,
            bool? includeDismissed,
            bool? includeStale,
            int? page,
            int? pageSize,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var (items, totalCount) = await discovery.SearchJobsAsync(
                query: query,
                location: location,
                remote: remote,
                workMode: workMode,
                source: source,
                employmentType: employmentType,
                experienceLevel: experienceLevel,
                saved: saved,
                includeDismissed: includeDismissed ?? false,
                includeStale: includeStale ?? false,
                page: page ?? 1,
                pageSize: pageSize ?? 50,
                ct: ct);

            httpContext.Response.Headers["X-Total-Count"] = totalCount.ToString();
            return Results.Ok(items);
        });

        group.MapGet("/{id:guid}", async (
            Guid id,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var job = await discovery.GetJobByIdAsync(id, ct);
            return job is null
                ? Results.NotFound(BuildError(httpContext, $"Job posting '{id}' was not found.", "NOT_FOUND"))
                : Results.Ok(job);
        });

        group.MapPost("/{id:guid}/save", async (
            Guid id,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var job = await discovery.SaveJobAsync(id, ct);
            return job is null
                ? Results.NotFound(BuildError(httpContext, $"Job posting '{id}' was not found.", "NOT_FOUND"))
                : Results.Ok(job);
        });

        group.MapDelete("/{id:guid}/save", async (
            Guid id,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var job = await discovery.UnsaveJobAsync(id, ct);
            return job is null
                ? Results.NotFound(BuildError(httpContext, $"Job posting '{id}' was not found.", "NOT_FOUND"))
                : Results.Ok(job);
        });

        group.MapPost("/{id:guid}/dismiss", async (
            Guid id,
            HttpContext httpContext,
            JobDiscoveryService discovery,
            CancellationToken ct) =>
        {
            var (ok, body, errorResult) = await TryReadOptionalBodyAsync<DismissJobRequest>(httpContext, ct);
            if (!ok) return errorResult!;

            var job = await discovery.DismissJobAsync(id, body?.Reason, ct);
            return job is null
                ? Results.NotFound(BuildError(httpContext, $"Job posting '{id}' was not found.", "NOT_FOUND"))
                : Results.Ok(job);
        });

        group.MapPost("/{id:guid}/restore", async (
            Guid id,
            JobDiscoveryService discovery,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var job = await discovery.RestoreJobAsync(id, ct);
            return job is null
                ? Results.NotFound(BuildError(httpContext, $"Job posting '{id}' was not found.", "NOT_FOUND"))
                : Results.Ok(job);
        });

        group.MapGet("/matches", async (
            bool? includeDismissed,
            bool? includeStale,
            int? minScore,
            JobMatchingService matching,
            CancellationToken ct) =>
        {
            var matches = await matching.GetMatchesAsync(
                includeDismissed: includeDismissed ?? false,
                includeStale: includeStale ?? false,
                minScore: minScore,
                ct: ct);
            return Results.Ok(matches);
        });

        group.MapPost("/{id:guid}/analyze-match", async (
            Guid id,
            JobMatchingService matching,
            AiAssistantService ai,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            try
            {
                var insight = await matching.AnalyzeMatchWithAiAsync(id, ai, ct);
                return Results.Ok(insight);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(BuildError(httpContext, ex.Message, "NOT_FOUND"));
            }
        });

        return app;
    }

    private static ApiErrorResponse BuildError(HttpContext httpContext, string message, string code)
    {
        var correlationId = httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString() ?? httpContext.TraceIdentifier;
        return new ApiErrorResponse(message, code, correlationId);
    }

    private static async Task<(bool Ok, T? Value, IResult? ErrorResult)> TryReadOptionalBodyAsync<T>(
        HttpContext httpContext,
        CancellationToken ct)
    {
        var hasContentLength = httpContext.Request.ContentLength is > 0;
        var isChunked = httpContext.Request.Headers.TransferEncoding.Count > 0;

        if (!hasContentLength && !isChunked)
            return (true, default, null);

        try
        {
            var value = await httpContext.Request.ReadFromJsonAsync<T>(ct);
            return (true, value, null);
        }
        catch (JsonException)
        {
            return (false, default, Results.BadRequest(BuildError(httpContext, "The request body contains invalid JSON.", "INVALID_JSON")));
        }
        catch (BadHttpRequestException ex)
        {
            return (false, default, Results.BadRequest(BuildError(httpContext, ex.Message, "BAD_REQUEST")));
        }
    }
}
