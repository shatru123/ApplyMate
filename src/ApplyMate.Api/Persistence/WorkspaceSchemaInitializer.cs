using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

/// <summary>
/// Bridges existing single-workspace databases to workspace-owned rows without discarding
/// existing candidate data. Future schema changes should be represented by EF migrations.
/// </summary>
public static class WorkspaceSchemaInitializer
{
    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsRelational() ||
            db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) != true)
            return;

        const string localId = "a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01";
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "Workspaces" (
                "Id" uuid NOT NULL,
                "Name" character varying(200) NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_Workspaces" PRIMARY KEY ("Id")
            );

            CREATE TABLE IF NOT EXISTS "UserAccounts" (
                "Id" uuid NOT NULL,
                "WorkspaceId" uuid NOT NULL,
                "Email" character varying(254) NOT NULL,
                "NormalizedEmail" character varying(254) NOT NULL,
                "PasswordHash" character varying(500) NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "LastLoginAtUtc" timestamp with time zone NULL,
                CONSTRAINT "PK_UserAccounts" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_UserAccounts_Workspaces_WorkspaceId"
                    FOREIGN KEY ("WorkspaceId") REFERENCES "Workspaces" ("Id") ON DELETE CASCADE
            );

            INSERT INTO "Workspaces" ("Id", "Name", "CreatedAtUtc")
            VALUES ('a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01', 'Local Workspace', CURRENT_TIMESTAMP)
            ON CONFLICT ("Id") DO NOTHING;

            ALTER TABLE "CandidateProfiles" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "CandidateSuggestions" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "ResumeDocuments" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "TailoredResumes" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "JobSources" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "DiscoveryRuns" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "JobPostings" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "JobApplications" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "ApplicationEvents" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "FollowUpTasks" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "InterviewPrepItems" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "WorkspaceSettings" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';
            ALTER TABLE "UserAccounts" ADD COLUMN IF NOT EXISTS "ExtensionApiKeyHash" character varying(64) NULL;
            ALTER TABLE "AiUsageLogs" ADD COLUMN IF NOT EXISTS "WorkspaceId" uuid NOT NULL DEFAULT 'a88a4a8f-47a1-4ee6-9f9a-8ecf51ed9a01';

            ALTER TABLE "CandidateProfiles" DROP CONSTRAINT IF EXISTS "PK_CandidateProfiles";
            ALTER TABLE "CandidateProfiles" ADD CONSTRAINT "PK_CandidateProfiles" PRIMARY KEY ("WorkspaceId", "Id");
            ALTER TABLE "WorkspaceSettings" DROP CONSTRAINT IF EXISTS "PK_WorkspaceSettings";
            ALTER TABLE "WorkspaceSettings" ADD CONSTRAINT "PK_WorkspaceSettings" PRIMARY KEY ("WorkspaceId", "Id");

            DROP INDEX IF EXISTS "IX_JobSources_Provider_BoardSlug";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_JobSources_WorkspaceId_Provider_BoardSlug"
                ON "JobSources" ("WorkspaceId", "Provider", "BoardSlug");
            DROP INDEX IF EXISTS "IX_JobPostings_ExternalId";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_JobPostings_WorkspaceId_ExternalId"
                ON "JobPostings" ("WorkspaceId", "ExternalId");
            DROP INDEX IF EXISTS "IX_JobApplications_JobPostingId";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_JobApplications_WorkspaceId_JobPostingId"
                ON "JobApplications" ("WorkspaceId", "JobPostingId");

            CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserAccounts_NormalizedEmail"
                ON "UserAccounts" ("NormalizedEmail");
            CREATE INDEX IF NOT EXISTS "IX_UserAccounts_WorkspaceId"
                ON "UserAccounts" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_CandidateSuggestions_WorkspaceId"
                ON "CandidateSuggestions" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_ResumeDocuments_WorkspaceId"
                ON "ResumeDocuments" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_TailoredResumes_WorkspaceId"
                ON "TailoredResumes" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_JobSources_WorkspaceId"
                ON "JobSources" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_DiscoveryRuns_WorkspaceId"
                ON "DiscoveryRuns" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_JobPostings_WorkspaceId"
                ON "JobPostings" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_JobApplications_WorkspaceId"
                ON "JobApplications" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_ApplicationEvents_WorkspaceId"
                ON "ApplicationEvents" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_FollowUpTasks_WorkspaceId"
                ON "FollowUpTasks" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_InterviewPrepItems_WorkspaceId"
                ON "InterviewPrepItems" ("WorkspaceId");
            CREATE INDEX IF NOT EXISTS "IX_AiUsageLogs_WorkspaceId"
                ON "AiUsageLogs" ("WorkspaceId");
            """, ct);

        _ = localId;
    }
}
