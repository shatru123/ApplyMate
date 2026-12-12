using System.Text.Json;

namespace ApplyMate.Api;

public sealed class AiAssistantService(
    GeminiApiClient gemini,
    AppDbContext db)
{
    public async Task<JsonDocument> InvokeStructuredWorkflowAsync(
        string workflow,
        string prompt,
        string systemInstruction,
        object jsonSchema,
        string thinkingLevel,
        CancellationToken ct)
    {
        var result = await ExecuteLoggedAsync(
            new GeminiInteractionRequest(
                Workflow: workflow,
                Prompt: prompt,
                SystemInstruction: $"{systemInstruction}\n\n{AiPromptsAndSchemas.GroundingSafetyRule}",
                JsonOutput: true,
                JsonSchema: jsonSchema,
                ThinkingLevel: thinkingLevel,
                MaxOutputTokens: 32768),
            ct);

        try
        {
            return JsonDocument.Parse(result.Text);
        }
        catch (JsonException ex)
        {
            throw new GeminiApiException(
                GeminiErrorCategory.InvalidResponse,
                $"AI response for workflow '{workflow}' was not valid JSON.",
                innerException: ex);
        }
    }

    public async Task<string> InvokeTextWorkflowAsync(
        string workflow,
        string prompt,
        string systemInstruction,
        string thinkingLevel,
        CancellationToken ct)
    {
        var result = await ExecuteLoggedAsync(
            new GeminiInteractionRequest(
                Workflow: workflow,
                Prompt: prompt,
                SystemInstruction: $"{systemInstruction}\n\n{AiPromptsAndSchemas.GroundingSafetyRule}",
                JsonOutput: false,
                ThinkingLevel: thinkingLevel,
                MaxOutputTokens: 32768),
            ct);
        return result.Text;
    }

    private async Task<GeminiInteractionResult> ExecuteLoggedAsync(
        GeminiInteractionRequest request,
        CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        try
        {
            var result = await gemini.CreateInteractionAsync(request, ct);
            db.AiUsageLogs.Add(new AiUsageLog
            {
                Workflow = request.Workflow,
                Model = result.Model,
                ApiEndpoint = "interactions",
                Success = true,
                InputTokens = result.Usage.InputTokens,
                OutputTokens = result.Usage.OutputTokens,
                ThoughtTokens = result.Usage.ThoughtTokens,
                TotalTokens = result.Usage.TotalTokens,
                LatencyMs = result.LatencyMs,
                CreatedAtUtc = started
            });
            await db.SaveChangesAsync(ct);
            return result;
        }
        catch (GeminiApiException gex)
        {
            db.AiUsageLogs.Add(new AiUsageLog
            {
                Workflow = request.Workflow,
                Model = gemini.ConfiguredModel,
                ApiEndpoint = "interactions",
                Success = false,
                ErrorCategory = gex.Category.ToString(),
                LatencyMs = (long)(DateTime.UtcNow - started).TotalMilliseconds,
                CreatedAtUtc = started
            });
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    public static string BuildCandidateFactContext(CandidateProfile profile, ResumeDocument? primaryResume = null)
    {
        var context = new
        {
            profile.FullName,
            profile.Headline,
            profile.Summary,
            profile.YearsExperience,
            profile.Skills,
            profile.Locations,
            profile.PreferredWorkModes,
            profile.PreferredJobTitles,
            profile.EmploymentTypes,
            profile.RemotePreferred,
            profile.NoticePeriod,
            profile.WorkAuthorization,
            EmploymentHistory = TryParseRawJson(profile.EmploymentHistoryJson),
            Education = TryParseRawJson(profile.EducationJson),
            Projects = TryParseRawJson(profile.ProjectsJson),
            Achievements = TryParseRawJson(profile.AchievementsJson),
            Certifications = TryParseRawJson(profile.CertificationsJson),
            ResumeTextExcerpt = primaryResume is null
                ? ""
                : primaryResume.ExtractedText[..Math.Min(primaryResume.ExtractedText.Length, 8000)]
        };

        return JsonSerializer.Serialize(context);
    }

    public static string BuildVacancyFactContext(JobPosting job)
    {
        var context = new
        {
            job.Title,
            job.Company,
            job.Location,
            job.WorkMode,
            job.EmploymentType,
            job.ExperienceLevel,
            job.IsRemote,
            job.Skills,
            job.PreferredSkills,
            Description = job.Description[..Math.Min(job.Description.Length, 10000)]
        };

        return JsonSerializer.Serialize(context);
    }

    private static JsonElement TryParseRawJson(string? raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "[]" : raw);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var empty = JsonDocument.Parse("[]");
            return empty.RootElement.Clone();
        }
    }
}
