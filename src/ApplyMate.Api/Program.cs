using ApplyMate.Api;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddHttpClient("openai", c => c.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddHttpClient("jobs", c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<IResumeProfileParser, ResumeProfileParser>();
builder.Services.AddScoped<JobDiscoveryService>();

if (builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase("ApplyMateTests"));
}
else
{
    builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("ApplyMate")
        ?? "Host=postgres;Port=5432;Database=applymate;Username=applymate;Password=local-dev-password"));
}

builder.Services.AddCors(options => options.AddPolicy("local-web",
    policy => policy.SetIsOriginAllowed(origin =>
            origin.Equals("http://localhost:3000", StringComparison.OrdinalIgnoreCase) ||
            origin.Equals("http://127.0.0.1:3000", StringComparison.OrdinalIgnoreCase) ||
            origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
        .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors("local-web");
app.MapOpenApi();

var resumeRoot = builder.Configuration["Storage:ResumePath"] ?? Path.Combine(app.Environment.ContentRootPath, "data", "resumes");
Directory.CreateDirectory(resumeRoot);

// Local-only personal workspace: wait for Postgres and create the MVP schema.
for (var attempt = 1; attempt <= 20; attempt++)
{
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        if (!await db.CandidateProfiles.AnyAsync())
            db.CandidateProfiles.Add(new CandidateProfile { Id = 1 });
        await db.SaveChangesAsync();
        break;
    }
    catch when (attempt < 20) { await Task.Delay(TimeSpan.FromSeconds(2)); }
}

app.MapGet("/health", async (AppDbContext db) =>
{
    var database = await db.Database.CanConnectAsync();
    return database ? Results.Ok(new { status = "healthy", database = "connected", service = "ApplyMate.Api" })
        : Results.Problem("Database unavailable", statusCode: 503);
});

app.MapGet("/api/v1/candidate/profile", async (AppDbContext db) =>
{
    var profile = await db.CandidateProfiles.FindAsync(1) ?? new CandidateProfile { Id = 1 };
    return Results.Ok(profile);
});

app.MapPut("/api/v1/candidate/profile", async (CandidateProfileRequest request, AppDbContext db) =>
{
    var profile = await db.CandidateProfiles.FindAsync(1) ?? new CandidateProfile { Id = 1 };
    profile.FullName = request.FullName.Trim();
    profile.Email = request.Email.Trim();
    profile.Phone = request.Phone.Trim();
    profile.Headline = request.Headline.Trim();
    profile.Summary = request.Summary.Trim();
    profile.YearsExperience = Math.Max(0, request.YearsExperience);
    profile.Skills = request.Skills.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    profile.Locations = request.Locations.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    profile.RemotePreferred = request.RemotePreferred;
    profile.NoticePeriod = request.NoticePeriod;
    profile.ExpectedSalary = request.ExpectedSalary;
    profile.EmploymentHistoryJson = IsJsonArray(request.EmploymentHistoryJson) ? request.EmploymentHistoryJson! : "[]";
    profile.EducationJson = IsJsonArray(request.EducationJson) ? request.EducationJson! : "[]";
    profile.UpdatedAtUtc = DateTime.UtcNow;
    db.CandidateProfiles.Update(profile);
    await db.SaveChangesAsync();
    return Results.Ok(profile);
});

app.MapGet("/api/v1/resumes", async (AppDbContext db) =>
    Results.Ok(await db.ResumeDocuments.OrderByDescending(x => x.UploadedAtUtc)
        .Select(x => new { x.Id, x.FileName, x.ContentType, x.SizeBytes, x.UploadedAtUtc }).ToListAsync()));

app.MapPost("/api/v1/resumes", async (IFormFile file, AppDbContext db, IResumeProfileParser parser, CancellationToken ct) =>
{
    if (file is null || file.Length == 0) return Results.BadRequest(new { error = "Choose a non-empty resume file." });
    if (file.Length > 10 * 1024 * 1024) return Results.BadRequest(new { error = "Resume must be 10 MB or smaller." });
    var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
    if (extension is not (".pdf" or ".docx")) return Results.BadRequest(new { error = "Only PDF and DOCX files are supported." });

    var id = Guid.NewGuid();
    var storagePath = Path.Combine(resumeRoot, id + extension);
    await using (var output = File.Create(storagePath)) await file.CopyToAsync(output, ct);
    string text;
    try { text = ResumeTextExtractor.Extract(storagePath, extension); }
    catch
    {
        File.Delete(storagePath);
        return Results.BadRequest(new { error = "The file could not be read. Use a text-based PDF or valid DOCX." });
    }
    if (string.IsNullOrWhiteSpace(text))
    {
        File.Delete(storagePath);
        return Results.BadRequest(new { error = "No readable text was found. Scanned/image-only PDFs are not supported yet." });
    }

    var parsed = await parser.ParseAsync(text, ct);
    var resume = new ResumeDocument
    {
        Id = id, FileName = Path.GetFileName(file.FileName), StoragePath = storagePath,
        ContentType = file.ContentType, SizeBytes = checked((int)file.Length), ExtractedText = text[..Math.Min(text.Length, 30000)]
    };
    db.ResumeDocuments.Add(resume);
    var profile = await db.CandidateProfiles.FindAsync(1) ?? new CandidateProfile { Id = 1 };
    profile.FullName = parsed.FullName;
    profile.Email = parsed.Email;
    profile.Phone = parsed.Phone;
    profile.Headline = parsed.Headline;
    profile.Summary = parsed.Summary;
    profile.YearsExperience = parsed.YearsExperience;
    profile.Skills = parsed.Skills;
    profile.Locations = parsed.Locations;
    profile.EmploymentHistoryJson = parsed.EmploymentHistoryJson;
    profile.EducationJson = parsed.EducationJson;
    profile.UpdatedAtUtc = DateTime.UtcNow;
    db.CandidateProfiles.Update(profile);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { resumeId = id, fileName = resume.FileName, extractedCharacters = text.Length, warning = parsed.Warning, profile });
}).DisableAntiforgery();

app.MapPost("/api/v1/jobs/discover", async (JobDiscoveryRequest request, JobDiscoveryService discovery, AppDbContext db, CancellationToken ct) =>
{
    var jobs = await discovery.DiscoverAsync(request, ct);
    var existing = await db.JobPostings.ToDictionaryAsync(x => x.ExternalId, StringComparer.OrdinalIgnoreCase, ct);
    var added = 0;
    foreach (var job in jobs)
    {
        if (existing.TryGetValue(job.ExternalId, out var stored))
        {
            stored.Title = job.Title; stored.Location = job.Location; stored.Description = job.Description;
            stored.Url = job.Url; stored.IsRemote = job.IsRemote; stored.Skills = job.Skills; stored.DiscoveredAtUtc = DateTime.UtcNow;
        }
        else { db.JobPostings.Add(job); added++; }
    }
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { received = jobs.Count, added, totalStored = await db.JobPostings.CountAsync(ct), jobs });
});

app.MapGet("/api/v1/jobs", async (string? query, string? location, bool? remote, AppDbContext db) =>
{
    var jobs = db.JobPostings.AsNoTracking().AsQueryable();
    if (!string.IsNullOrWhiteSpace(query))
        jobs = jobs.Where(x => x.Title.ToLower().Contains(query.ToLower()) || x.Company.ToLower().Contains(query.ToLower()) || x.Description.ToLower().Contains(query.ToLower()));
    if (!string.IsNullOrWhiteSpace(location)) jobs = jobs.Where(x => x.Location.ToLower().Contains(location.ToLower()));
    if (remote is not null) jobs = jobs.Where(x => x.IsRemote == remote);
    return Results.Ok(await jobs.OrderByDescending(x => x.DiscoveredAtUtc).Take(250).ToListAsync());
});

app.MapGet("/api/v1/jobs/matches", async (AppDbContext db) =>
{
    var profile = await db.CandidateProfiles.FindAsync(1) ?? new CandidateProfile { Id = 1 };
    var jobs = await db.JobPostings.AsNoTracking().ToListAsync();
    var matches = jobs.Select(job =>
    {
        var matched = profile.Skills.Intersect(job.Skills, StringComparer.OrdinalIgnoreCase).ToList();
        var missing = job.Skills.Except(matched, StringComparer.OrdinalIgnoreCase).ToList();
        var skillScore = job.Skills.Count == 0 ? 35 : (int)Math.Round(80d * matched.Count / job.Skills.Count);
        var remoteBonus = job.IsRemote && profile.RemotePreferred ? 10 : 0;
        var titleBonus = profile.Skills.Any(s => job.Title.Contains(s, StringComparison.OrdinalIgnoreCase)) ? 10 : 0;
        var score = Math.Min(100, skillScore + remoteBonus + titleBonus);
        var explanation = job.Skills.Count == 0 ? "No recognizable skills were detected in the vacancy; inspect the description."
            : $"Matched {matched.Count} of {job.Skills.Count} detected skills" + (job.IsRemote && profile.RemotePreferred ? "; remote preference matches." : ".");
        return new JobMatchResult(job, score, matched, missing, explanation);
    }).OrderByDescending(x => x.Score).ToList();
    return Results.Ok(matches);
});

app.MapGet("/api/v1/applications", async (AppDbContext db) =>
    Results.Ok(await db.JobApplications.Include(x => x.JobPosting).OrderByDescending(x => x.UpdatedAtUtc).ToListAsync()));

app.MapPost("/api/v1/applications", async (CreateApplicationRequest request, AppDbContext db) =>
{
    var job = await db.JobPostings.FindAsync(request.JobPostingId);
    if (job is null) return Results.NotFound(new { error = "Job not found. Refresh job discovery." });
    if (await db.JobApplications.AnyAsync(x => x.JobPostingId == request.JobPostingId))
        return Results.Conflict(new { error = "An application record already exists for this job." });
    if (request.ResumeDocumentId is not null && !await db.ResumeDocuments.AnyAsync(x => x.Id == request.ResumeDocumentId))
        return Results.BadRequest(new { error = "Selected resume does not exist." });
    var appRecord = new JobApplication { JobPostingId = job.Id, ResumeDocumentId = request.ResumeDocumentId, Notes = request.Notes ?? "", CoverLetter = request.CoverLetter ?? "" };
    db.JobApplications.Add(appRecord);
    await db.SaveChangesAsync();
    return Results.Created($"/api/v1/applications/{appRecord.Id}", appRecord);
});

app.MapPut("/api/v1/applications/{id:guid}", async (Guid id, UpdateApplicationRequest request, AppDbContext db) =>
{
    var allowed = new[] { "Prepared", "Applied", "Interview", "Offer", "Rejected", "Withdrawn" };
    if (!allowed.Contains(request.Status, StringComparer.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "Status must be Prepared, Applied, Interview, Offer, Rejected or Withdrawn." });
    var application = await db.JobApplications.FindAsync(id);
    if (application is null) return Results.NotFound();
    application.Status = allowed.First(x => x.Equals(request.Status, StringComparison.OrdinalIgnoreCase));
    if (request.Notes is not null) application.Notes = request.Notes;
    application.UpdatedAtUtc = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return Results.Ok(application);
});

app.MapPost("/api/v1/applications/{id:guid}/draft-cover-letter", async (Guid id, AppDbContext db, IHttpClientFactory clients, IConfiguration config, CancellationToken ct) =>
{
    var application = await db.JobApplications.Include(x => x.JobPosting).FirstOrDefaultAsync(x => x.Id == id, ct);
    if (application?.JobPosting is null) return Results.NotFound();
    var profile = await db.CandidateProfiles.FindAsync([1], ct) ?? new CandidateProfile { Id = 1 };
    var key = config["OpenAI:ApiKey"];
    if (string.IsNullOrWhiteSpace(key)) return Results.BadRequest(new { error = "Configure OPENAI_API_KEY to generate a cover letter." });
    var http = clients.CreateClient("openai");
    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
    var prompt = $"Write a concise, tailored cover letter using only these facts. Candidate: {profile.FullName}; headline: {profile.Headline}; years experience: {profile.YearsExperience}; skills: {string.Join(", ", profile.Skills)}; summary: {profile.Summary}. Job: {application.JobPosting.Title} at {application.JobPosting.Company}. Description: {application.JobPosting.Description[..Math.Min(5000, application.JobPosting.Description.Length)]}. Do not invent achievements, metrics, employers or qualifications.";
    var body = new { model = config["OpenAI:Model"] ?? "gpt-4.1-mini", messages = new[] { new { role = "user", content = prompt } }, temperature = 0.4 };
    using var response = await http.PostAsync((config["OpenAI:BaseUrl"] ?? "https://api.openai.com/v1").TrimEnd('/') + "/chat/completions",
        new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"), ct);
    if (!response.IsSuccessStatusCode) return Results.Problem("The AI provider could not generate a cover letter.", statusCode: 502);
    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    application.CoverLetter = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    application.UpdatedAtUtc = DateTime.UtcNow;
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { coverLetter = application.CoverLetter });
});

app.Run();

static bool IsJsonArray(string? value)
{
    if (string.IsNullOrWhiteSpace(value)) return false;
    try { using var doc = JsonDocument.Parse(value); return doc.RootElement.ValueKind == JsonValueKind.Array; }
    catch (JsonException) { return false; }
}

public partial class Program { }
