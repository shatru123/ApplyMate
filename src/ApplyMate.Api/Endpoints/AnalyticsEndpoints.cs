namespace ApplyMate.Api;

public static class AnalyticsEndpoints
{
    public static IEndpointRouteBuilder MapAnalyticsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/analytics/overview", async (
            DateTime? fromUtc,
            DateTime? toUtc,
            string? source,
            AnalyticsService service,
            CancellationToken ct) =>
        {
            var overview = await service.GetOverviewAsync(fromUtc, toUtc, source, ct);
            return Results.Ok(overview);
        });

        app.MapGet("/api/v1/analytics/export", async (
            string? format,
            DateTime? fromUtc,
            DateTime? toUtc,
            string? source,
            AnalyticsService service,
            CancellationToken ct) =>
        {
            var export = await service.ExportOverviewAsync(fromUtc, toUtc, source, format ?? "json", ct);
            return Results.File(export.Bytes, export.ContentType, export.FileName);
        });

        return app;
    }
}
