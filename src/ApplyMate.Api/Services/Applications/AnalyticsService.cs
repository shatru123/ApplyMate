using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed record ConversionRatesDto(
    double SavedToPreparedPct,
    double PreparedToSubmittedPct,
    double SubmittedToInterviewPct,
    double InterviewToOfferPct);

public sealed record ActivityPointDto(
    string Date,
    int JobsDiscovered,
    int ApplicationsStarted,
    int ApplicationsSubmitted);

public sealed record SourceBreakdownDto(
    string Source,
    int JobsDiscovered,
    int JobsSaved,
    int ApplicationsTotal,
    int ApplicationsSubmitted,
    int InterviewsReceived,
    int OffersReceived);

public sealed record RoleCategoryBreakdownDto(
    string RoleCategory,
    int Total,
    int Prepared,
    int Submitted,
    int InterviewsReceived,
    int OffersReceived);

public sealed record DueFollowUpDto(
    string Kind,
    Guid? TaskId,
    Guid JobApplicationId,
    string Company,
    string JobTitle,
    string Stage,
    string Title,
    DateTime DueAtUtc,
    bool IsOverdue,
    string Notes);

public sealed record UpcomingInterviewDto(
    Guid JobApplicationId,
    Guid JobPostingId,
    string Company,
    string JobTitle,
    string Stage,
    DateTime InterviewAtUtc,
    string? RecruiterName,
    string? RecruiterEmail);

public sealed record AnalyticsOverviewDto(
    DateTime? FromUtc,
    DateTime? ToUtc,
    string? SourceFilter,
    int JobsDiscovered,
    int JobsSaved,
    int JobsDismissed,
    int ApplicationsTotal,
    int ApplicationsPrepared,
    int ApplicationsReadyForReview,
    int ApplicationsSubmitted,
    int Assessments,
    int Screenings,
    int InterviewsReceived,
    int OffersReceived,
    int Rejections,
    int Withdrawn,
    int FollowUpsDueCount,
    int OverdueFollowUpsCount,
    int UpcomingInterviewsCount,
    ConversionRatesDto ConversionRates,
    IReadOnlyDictionary<string, string> MetricDefinitions,
    IReadOnlyDictionary<string, int> StagesBreakdown,
    List<ActivityPointDto> ActivityOverTime,
    List<SourceBreakdownDto> BySource,
    List<RoleCategoryBreakdownDto> ByRoleCategory,
    List<DueFollowUpDto> DueTasks,
    List<UpcomingInterviewDto> UpcomingInterviews);

public sealed class AnalyticsService(AppDbContext db)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly HashSet<string> PreparedStages = new(StringComparer.OrdinalIgnoreCase)
    {
        ApplicationStages.Discovered,
        ApplicationStages.Interested,
        ApplicationStages.Saved,
        ApplicationStages.Preparing,
        ApplicationStages.ReadyForReview
    };

    private static readonly HashSet<string> SubmittedStages = new(StringComparer.OrdinalIgnoreCase)
    {
        ApplicationStages.Applied,
        ApplicationStages.Assessment,
        ApplicationStages.RecruiterScreening,
        ApplicationStages.Interview,
        ApplicationStages.Offer,
        ApplicationStages.Rejected
    };

    public async Task<AnalyticsOverviewDto> GetOverviewAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        string? source,
        CancellationToken ct)
    {
        var normalizedFrom = fromUtc is not null ? ApplicationService.EnsureUtc(fromUtc.Value) : (DateTime?)null;
        var normalizedTo = toUtc is not null ? ApplicationService.EnsureUtc(toUtc.Value) : (DateTime?)null;

        if (normalizedFrom is not null && normalizedTo is not null && normalizedFrom > normalizedTo)
            throw new ArgumentException("fromUtc must be less than or equal to toUtc.");

        var sourceFilter = string.IsNullOrWhiteSpace(source) ? null : source.Trim();

        var allJobs = await db.JobPostings.AsNoTracking().ToListAsync(ct);
        var allApps = await db.JobApplications
            .AsNoTracking()
            .Include(x => x.JobPosting)
            .ToListAsync(ct);
        var allTasks = await db.FollowUpTasks.AsNoTracking().ToListAsync(ct);
        var allEvents = await db.ApplicationEvents.AsNoTracking().ToListAsync(ct);

        var jobs = allJobs.Where(j =>
            (normalizedFrom is null || j.DiscoveredAtUtc >= normalizedFrom.Value) &&
            (normalizedTo is null || j.DiscoveredAtUtc <= normalizedTo.Value) &&
            (sourceFilter is null || MatchesSource(j.Source, sourceFilter)))
            .ToList();

        var apps = allApps.Where(a =>
            (normalizedFrom is null || (a.AppliedAtUtc ?? a.CreatedAtUtc) >= normalizedFrom.Value) &&
            (normalizedTo is null || (a.AppliedAtUtc ?? a.CreatedAtUtc) <= normalizedTo.Value) &&
            (sourceFilter is null || (a.JobPosting is not null && MatchesSource(a.JobPosting.Source, sourceFilter))))
            .ToList();

        var filteredAppIds = apps.Select(a => a.Id).ToHashSet();
        var appsById = apps.ToDictionary(a => a.Id);

        var interviewEventAppIds = allEvents
            .Where(e => string.Equals(e.ToStage, ApplicationStages.Interview, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.JobApplicationId)
            .ToHashSet();

        static bool IsSubmitted(JobApplication app) =>
            SubmittedStages.Contains(app.Status) || app.AppliedAtUtc is not null;

        bool HasInterview(JobApplication app) =>
            string.Equals(app.Status, ApplicationStages.Interview, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(app.Status, ApplicationStages.Offer, StringComparison.OrdinalIgnoreCase) ||
            app.InterviewAtUtc is not null ||
            interviewEventAppIds.Contains(app.Id);

        var jobsDiscovered = jobs.Count;
        var jobsSaved = jobs.Count(j => j.IsSaved);
        var jobsDismissed = jobs.Count(j => j.IsDismissed);

        var applicationsTotal = apps.Count;
        var applicationsPrepared = apps.Count(a => PreparedStages.Contains(a.Status));
        var applicationsReadyForReview = apps.Count(a =>
            string.Equals(a.Status, ApplicationStages.ReadyForReview, StringComparison.OrdinalIgnoreCase));
        var applicationsSubmitted = apps.Count(IsSubmitted);
        var assessments = apps.Count(a =>
            string.Equals(a.Status, ApplicationStages.Assessment, StringComparison.OrdinalIgnoreCase));
        var screenings = apps.Count(a =>
            string.Equals(a.Status, ApplicationStages.RecruiterScreening, StringComparison.OrdinalIgnoreCase));
        var interviewsReceived = apps.Count(HasInterview);
        var offersReceived = apps.Count(a =>
            string.Equals(a.Status, ApplicationStages.Offer, StringComparison.OrdinalIgnoreCase));
        var rejections = apps.Count(a =>
            string.Equals(a.Status, ApplicationStages.Rejected, StringComparison.OrdinalIgnoreCase));
        var withdrawn = apps.Count(a =>
            string.Equals(a.Status, ApplicationStages.Withdrawn, StringComparison.OrdinalIgnoreCase));

        var pipelinePreparedOrSubmitted = applicationsPrepared + applicationsSubmitted;
        var conversionRates = new ConversionRatesDto(
            SavedToPreparedPct: jobsSaved == 0
                ? 0.0
                : Math.Round(100.0 * Math.Min(jobsSaved, pipelinePreparedOrSubmitted) / jobsSaved, 1),
            PreparedToSubmittedPct: pipelinePreparedOrSubmitted == 0
                ? 0.0
                : Math.Round(100.0 * applicationsSubmitted / pipelinePreparedOrSubmitted, 1),
            SubmittedToInterviewPct: applicationsSubmitted == 0
                ? 0.0
                : Math.Round(100.0 * interviewsReceived / applicationsSubmitted, 1),
            InterviewToOfferPct: interviewsReceived == 0
                ? 0.0
                : Math.Round(100.0 * offersReceived / interviewsReceived, 1));

        var metricDefinitions = new Dictionary<string, string>
        {
            ["applicationsPrepared"] =
                "Pre-submission pipeline records in Discovered, Interested, Saved, Preparing, or ReadyForReview stages.",
            ["applicationsSubmitted"] =
                "Applications explicitly submitted (Applied, Assessment, RecruiterScreening, Interview, Offer, Rejected, or any record with AppliedAtUtc set). Incomplete pre-submission drafts are excluded.",
            ["savedToPreparedPct"] =
                "Percentage of saved jobs that entered preparation or submission: min(jobsSaved, applicationsPrepared + applicationsSubmitted) / jobsSaved * 100.",
            ["preparedToSubmittedPct"] =
                "Percentage of non-withdrawn pipeline applications that reached explicit submission: applicationsSubmitted / (applicationsPrepared + applicationsSubmitted) * 100.",
            ["submittedToInterviewPct"] =
                "Post-submission interview rate excluding incomplete pre-submission drafts from the denominator: interviewsReceived / applicationsSubmitted * 100.",
            ["interviewToOfferPct"] =
                "Offer conversion rate among applications that reached the interview stage (excluding pre-submission drafts): offersReceived / interviewsReceived * 100."
        };

        var stagesBreakdown = ApplicationStages.All.ToDictionary(
            stage => stage,
            stage => apps.Count(a => string.Equals(a.Status, stage, StringComparison.OrdinalIgnoreCase)));

        var activityOverTime = BuildActivityOverTime(jobs, apps);
        var bySource = BuildSourceBreakdown(jobs, apps, IsSubmitted, HasInterview);
        var byRoleCategory = BuildRoleCategoryBreakdown(apps, IsSubmitted, HasInterview);

        var now = DateTime.UtcNow;
        var dueTasks = BuildDueTasks(allTasks, apps, appsById, filteredAppIds, now);
        var overdueCount = dueTasks.Count(t => t.IsOverdue);

        var interviewCutoff = now.AddDays(-1);
        var upcomingInterviews = apps
            .Where(a =>
                a.InterviewAtUtc is not null &&
                a.InterviewAtUtc.Value >= interviewCutoff &&
                !string.Equals(a.Status, ApplicationStages.Rejected, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(a.Status, ApplicationStages.Withdrawn, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.InterviewAtUtc)
            .Select(a => new UpcomingInterviewDto(
                a.Id,
                a.JobPostingId,
                a.JobPosting?.Company ?? "",
                a.JobPosting?.Title ?? "",
                a.Status,
                a.InterviewAtUtc!.Value,
                a.RecruiterName,
                a.RecruiterEmail))
            .ToList();

        return new AnalyticsOverviewDto(
            normalizedFrom,
            normalizedTo,
            sourceFilter,
            jobsDiscovered,
            jobsSaved,
            jobsDismissed,
            applicationsTotal,
            applicationsPrepared,
            applicationsReadyForReview,
            applicationsSubmitted,
            assessments,
            screenings,
            interviewsReceived,
            offersReceived,
            rejections,
            withdrawn,
            dueTasks.Count,
            overdueCount,
            upcomingInterviews.Count,
            conversionRates,
            metricDefinitions,
            stagesBreakdown,
            activityOverTime,
            bySource,
            byRoleCategory,
            dueTasks,
            upcomingInterviews);
    }

    public async Task<ExportFileResult> ExportOverviewAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        string? source,
        string format,
        CancellationToken ct)
    {
        var overview = await GetOverviewAsync(fromUtc, toUtc, source, ct);
        var normalizedFormat = (format ?? "json").Trim().ToLowerInvariant();
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        if (normalizedFormat == "json")
        {
            var json = JsonSerializer.Serialize(overview, WebJsonOptions);
            return new ExportFileResult(
                Encoding.UTF8.GetBytes(json),
                "application/json",
                $"applymate-analytics-{stamp}.json");
        }

        if (normalizedFormat == "csv")
        {
            var sb = new StringBuilder();
            CsvExportHelper.AppendRow(sb, "Section", "Key", "Value1", "Value2", "Value3", "Value4", "Value5", "Value6");

            CsvExportHelper.AppendRow(sb, "Summary", "jobsDiscovered", overview.JobsDiscovered.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "jobsSaved", overview.JobsSaved.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "jobsDismissed", overview.JobsDismissed.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "applicationsTotal", overview.ApplicationsTotal.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "applicationsPrepared", overview.ApplicationsPrepared.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "applicationsReadyForReview", overview.ApplicationsReadyForReview.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "applicationsSubmitted", overview.ApplicationsSubmitted.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "assessments", overview.Assessments.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "screenings", overview.Screenings.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "interviewsReceived", overview.InterviewsReceived.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "offersReceived", overview.OffersReceived.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "rejections", overview.Rejections.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "withdrawn", overview.Withdrawn.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "followUpsDueCount", overview.FollowUpsDueCount.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "Summary", "upcomingInterviewsCount", overview.UpcomingInterviewsCount.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "ConversionRates", "savedToPreparedPct", overview.ConversionRates.SavedToPreparedPct.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "ConversionRates", "preparedToSubmittedPct", overview.ConversionRates.PreparedToSubmittedPct.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "ConversionRates", "submittedToInterviewPct", overview.ConversionRates.SubmittedToInterviewPct.ToString(CultureInfo.InvariantCulture));
            CsvExportHelper.AppendRow(sb, "ConversionRates", "interviewToOfferPct", overview.ConversionRates.InterviewToOfferPct.ToString(CultureInfo.InvariantCulture));

            foreach (var src in overview.BySource)
            {
                CsvExportHelper.AppendRow(sb,
                    "BySource",
                    src.Source,
                    src.JobsDiscovered.ToString(CultureInfo.InvariantCulture),
                    src.JobsSaved.ToString(CultureInfo.InvariantCulture),
                    src.ApplicationsTotal.ToString(CultureInfo.InvariantCulture),
                    src.ApplicationsSubmitted.ToString(CultureInfo.InvariantCulture),
                    src.InterviewsReceived.ToString(CultureInfo.InvariantCulture),
                    src.OffersReceived.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var role in overview.ByRoleCategory)
            {
                CsvExportHelper.AppendRow(sb,
                    "ByRoleCategory",
                    role.RoleCategory,
                    role.Total.ToString(CultureInfo.InvariantCulture),
                    role.Prepared.ToString(CultureInfo.InvariantCulture),
                    role.Submitted.ToString(CultureInfo.InvariantCulture),
                    role.InterviewsReceived.ToString(CultureInfo.InvariantCulture),
                    role.OffersReceived.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var day in overview.ActivityOverTime)
            {
                CsvExportHelper.AppendRow(sb,
                    "ActivityOverTime",
                    day.Date,
                    day.JobsDiscovered.ToString(CultureInfo.InvariantCulture),
                    day.ApplicationsStarted.ToString(CultureInfo.InvariantCulture),
                    day.ApplicationsSubmitted.ToString(CultureInfo.InvariantCulture));
            }

            return new ExportFileResult(
                Encoding.UTF8.GetBytes(sb.ToString()),
                "text/csv; charset=utf-8",
                $"applymate-analytics-{stamp}.csv");
        }

        throw new ArgumentException("Export format must be 'json' or 'csv'.");
    }

    private static List<ActivityPointDto> BuildActivityOverTime(List<JobPosting> jobs, List<JobApplication> apps)
    {
        var map = new SortedDictionary<string, (int Discovered, int Started, int Submitted)>(StringComparer.Ordinal);

        void Increment(DateTime utcDate, int d, int s, int sub)
        {
            var key = utcDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            map.TryGetValue(key, out var cur);
            map[key] = (cur.Discovered + d, cur.Started + s, cur.Submitted + sub);
        }

        foreach (var j in jobs)
            Increment(j.DiscoveredAtUtc, 1, 0, 0);

        foreach (var a in apps)
        {
            Increment(a.CreatedAtUtc, 0, 1, 0);
            if (a.AppliedAtUtc is not null)
                Increment(a.AppliedAtUtc.Value, 0, 0, 1);
        }

        return map
            .Select(kvp => new ActivityPointDto(kvp.Key, kvp.Value.Discovered, kvp.Value.Started, kvp.Value.Submitted))
            .ToList();
    }

    private static List<SourceBreakdownDto> BuildSourceBreakdown(
        List<JobPosting> jobs,
        List<JobApplication> apps,
        Func<JobApplication, bool> isSubmitted,
        Func<JobApplication, bool> hasInterview)
    {
        var sourceNames = jobs.Select(j => NormalizeSourceName(j.Source))
            .Concat(apps.Select(a => NormalizeSourceName(a.JobPosting?.Source)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var results = new List<SourceBreakdownDto>(sourceNames.Count);
        foreach (var src in sourceNames)
        {
            var srcJobs = jobs.Where(j => string.Equals(NormalizeSourceName(j.Source), src, StringComparison.OrdinalIgnoreCase)).ToList();
            var srcApps = apps.Where(a => string.Equals(NormalizeSourceName(a.JobPosting?.Source), src, StringComparison.OrdinalIgnoreCase)).ToList();

            results.Add(new SourceBreakdownDto(
                src,
                srcJobs.Count,
                srcJobs.Count(j => j.IsSaved),
                srcApps.Count,
                srcApps.Count(isSubmitted),
                srcApps.Count(hasInterview),
                srcApps.Count(a => string.Equals(a.Status, ApplicationStages.Offer, StringComparison.OrdinalIgnoreCase))));
        }

        return results
            .OrderByDescending(x => x.JobsDiscovered)
            .ThenByDescending(x => x.ApplicationsTotal)
            .ThenBy(x => x.Source, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<RoleCategoryBreakdownDto> BuildRoleCategoryBreakdown(
        List<JobApplication> apps,
        Func<JobApplication, bool> isSubmitted,
        Func<JobApplication, bool> hasInterview)
    {
        return apps
            .GroupBy(a => string.IsNullOrWhiteSpace(a.RoleCategory) ? "Uncategorized" : a.RoleCategory.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new RoleCategoryBreakdownDto(
                g.Key,
                g.Count(),
                g.Count(a => PreparedStages.Contains(a.Status)),
                g.Count(isSubmitted),
                g.Count(hasInterview),
                g.Count(a => string.Equals(a.Status, ApplicationStages.Offer, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Total)
            .ThenBy(x => x.RoleCategory, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<DueFollowUpDto> BuildDueTasks(
        List<FollowUpTask> allTasks,
        List<JobApplication> apps,
        Dictionary<Guid, JobApplication> appsById,
        HashSet<Guid> filteredAppIds,
        DateTime now)
    {
        var items = new List<DueFollowUpDto>();

        foreach (var task in allTasks)
        {
            if (task.IsCompleted || !filteredAppIds.Contains(task.JobApplicationId))
                continue;

            var app = appsById[task.JobApplicationId];
            items.Add(new DueFollowUpDto(
                "Task",
                task.Id,
                task.JobApplicationId,
                app.JobPosting?.Company ?? "",
                app.JobPosting?.Title ?? "",
                app.Status,
                task.Title,
                task.DueAtUtc,
                task.DueAtUtc <= now,
                task.Notes));
        }

        foreach (var app in apps)
        {
            if (app.FollowUpAtUtc is null) continue;
            if (string.Equals(app.Status, ApplicationStages.Rejected, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(app.Status, ApplicationStages.Withdrawn, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            items.Add(new DueFollowUpDto(
                "ApplicationFollowUp",
                null,
                app.Id,
                app.JobPosting?.Company ?? "",
                app.JobPosting?.Title ?? "",
                app.Status,
                $"Follow up on {app.JobPosting?.Title ?? "application"}",
                app.FollowUpAtUtc.Value,
                app.FollowUpAtUtc.Value <= now,
                app.RecruiterNotes ?? ""));
        }

        return items.OrderBy(x => x.DueAtUtc).ToList();
    }

    private static string NormalizeSourceName(string? source) =>
        string.IsNullOrWhiteSpace(source) ? "Unknown" : source.Trim();

    private static bool MatchesSource(string? jobSource, string filter)
    {
        if (string.IsNullOrWhiteSpace(jobSource)) return false;
        return jobSource.Equals(filter, StringComparison.OrdinalIgnoreCase) ||
               jobSource.StartsWith(filter + ":", StringComparison.OrdinalIgnoreCase);
    }
}
