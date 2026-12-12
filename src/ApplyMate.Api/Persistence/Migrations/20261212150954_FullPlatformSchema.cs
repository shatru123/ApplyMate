using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ApplyMate.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FullPlatformSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "StoragePath",
                table: "ResumeDocuments",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "ContentType",
                table: "ResumeDocuments",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "FileSha256",
                table: "ResumeDocuments",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsPrimary",
                table: "ResumeDocuments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ParseSource",
                table: "ResumeDocuments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Fallback");

            migrationBuilder.AddColumn<string>(
                name: "ParseStatus",
                table: "ResumeDocuments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Completed");

            migrationBuilder.AddColumn<string>(
                name: "ParseWarning",
                table: "ResumeDocuments",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ParsedProfileJson",
                table: "ResumeDocuments",
                type: "text",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "TargetRole",
                table: "ResumeDocuments",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VersionLabel",
                table: "ResumeDocuments",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "Uploaded Resume");

            migrationBuilder.AlterColumn<string>(
                name: "Source",
                table: "JobPostings",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<List<string>>(
                name: "Skills",
                table: "JobPostings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]",
                oldClrType: typeof(List<string>),
                oldType: "text[]");

            migrationBuilder.AlterColumn<string>(
                name: "Location",
                table: "JobPostings",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "ExternalId",
                table: "JobPostings",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "AiMatchAnalysisJson",
                table: "JobPostings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CanonicalKey",
                table: "JobPostings",
                type: "character varying(400)",
                maxLength: 400,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CanonicalUrl",
                table: "JobPostings",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CompensationText",
                table: "JobPostings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DismissReason",
                table: "JobPostings",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DismissedAtUtc",
                table: "JobPostings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmploymentType",
                table: "JobPostings",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "Full-time");

            migrationBuilder.AddColumn<string>(
                name: "ExperienceLevel",
                table: "JobPostings",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "Unspecified");

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAtUtc",
                table: "JobPostings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDismissed",
                table: "JobPostings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsSaved",
                table: "JobPostings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsStale",
                table: "JobPostings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSeenAtUtc",
                table: "JobPostings",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<string>(
                name: "LinkStatus",
                table: "JobPostings",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Valid");

            migrationBuilder.AddColumn<double>(
                name: "MinYearsExperience",
                table: "JobPostings",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "PreferredSkills",
                table: "JobPostings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<string>(
                name: "RequirementsJson",
                table: "JobPostings",
                type: "text",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<DateTime>(
                name: "SavedAtUtc",
                table: "JobPostings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkMode",
                table: "JobPostings",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Unknown");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "JobApplications",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Preparing",
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "ApplicationAnswersJson",
                table: "JobApplications",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<DateTime>(
                name: "AppliedAtUtc",
                table: "JobApplications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentsJson",
                table: "JobApplications",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "CompensationDetails",
                table: "JobApplications",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FollowUpAtUtc",
                table: "JobApplications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "InterviewAtUtc",
                table: "JobApplications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OutreachDraftsJson",
                table: "JobApplications",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "RecruiterEmail",
                table: "JobApplications",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecruiterName",
                table: "JobApplications",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecruiterNotes",
                table: "JobApplications",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RoleCategory",
                table: "JobApplications",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TailoredResumeId",
                table: "JobApplications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Summary",
                table: "CandidateProfiles",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<List<string>>(
                name: "Skills",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]",
                oldClrType: typeof(List<string>),
                oldType: "text[]");

            migrationBuilder.AlterColumn<string>(
                name: "Phone",
                table: "CandidateProfiles",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "NoticePeriod",
                table: "CandidateProfiles",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<List<string>>(
                name: "Locations",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]",
                oldClrType: typeof(List<string>),
                oldType: "text[]");

            migrationBuilder.AlterColumn<string>(
                name: "Headline",
                table: "CandidateProfiles",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "FullName",
                table: "CandidateProfiles",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "ExpectedSalary",
                table: "CandidateProfiles",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "CandidateProfiles",
                type: "character varying(254)",
                maxLength: 254,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "AchievementsJson",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "CertificationsJson",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "CurrentCompensation",
                table: "CandidateProfiles",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "EmploymentTypes",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY['Full-time']::text[]");

            migrationBuilder.AddColumn<string>(
                name: "GitHubUrl",
                table: "CandidateProfiles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkedInUrl",
                table: "CandidateProfiles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PortfolioUrl",
                table: "CandidateProfiles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "PreferredJobTitles",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<List<string>>(
                name: "PreferredWorkModes",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY['Remote']::text[]");

            migrationBuilder.AddColumn<string>(
                name: "ProjectsJson",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "SkillDetailsJson",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "WorkAuthorization",
                table: "CandidateProfiles",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiUsageLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Workflow = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ApiEndpoint = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Success = table.Column<bool>(type: "boolean", nullable: false),
                    ErrorCategory = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    InputTokens = table.Column<int>(type: "integer", nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: true),
                    ThoughtTokens = table.Column<int>(type: "integer", nullable: true),
                    TotalTokens = table.Column<int>(type: "integer", nullable: true),
                    LatencyMs = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiUsageLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    FromStage = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ToStage = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationEvents_JobApplications_JobApplicationId",
                        column: x => x.JobApplicationId,
                        principalTable: "JobApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CandidateSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ResumeDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    FieldName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SuggestedValueJson = table.Column<string>(type: "text", nullable: false),
                    Rationale = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ConfidenceNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReviewedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CandidateSuggestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CandidateSuggestions_ResumeDocuments_ResumeDocumentId",
                        column: x => x.ResumeDocumentId,
                        principalTable: "ResumeDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DiscoveryRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    SourcesAttempted = table.Column<int>(type: "integer", nullable: false),
                    JobsFetched = table.Column<int>(type: "integer", nullable: false),
                    JobsAdded = table.Column<int>(type: "integer", nullable: false),
                    JobsUpdated = table.Column<int>(type: "integer", nullable: false),
                    DuplicatesSkipped = table.Column<int>(type: "integer", nullable: false),
                    JobsMarkedStale = table.Column<int>(type: "integer", nullable: false),
                    ProviderReportsJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscoveryRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FollowUpTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    DueAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsCompleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FollowUpTasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FollowUpTasks_JobApplications_JobApplicationId",
                        column: x => x.JobApplicationId,
                        principalTable: "JobApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InterviewPrepItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobPostingId = table.Column<Guid>(type: "uuid", nullable: true),
                    JobApplicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Question = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    StarOutlineJson = table.Column<string>(type: "text", nullable: false),
                    CandidateDraftAnswer = table.Column<string>(type: "text", nullable: false),
                    EvaluationFeedback = table.Column<string>(type: "text", nullable: false),
                    EvaluationScore = table.Column<int>(type: "integer", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: false),
                    IsSaved = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InterviewPrepItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InterviewPrepItems_JobApplications_JobApplicationId",
                        column: x => x.JobApplicationId,
                        principalTable: "JobApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InterviewPrepItems_JobPostings_JobPostingId",
                        column: x => x.JobPostingId,
                        principalTable: "JobPostings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobSources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    BoardSlug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultKeywords = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    LastSyncedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastSyncStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LastJobCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TailoredResumes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobPostingId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceResumeDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    TargetRole = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Company = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    VacancyAnalysisJson = table.Column<string>(type: "text", nullable: false),
                    ImprovementSuggestionsJson = table.Column<string>(type: "text", nullable: false),
                    ContentJson = table.Column<string>(type: "text", nullable: false),
                    RenderedMarkdown = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TailoredResumes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TailoredResumes_JobPostings_JobPostingId",
                        column: x => x.JobPostingId,
                        principalTable: "JobPostings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TailoredResumes_ResumeDocuments_SourceResumeDocumentId",
                        column: x => x.SourceResumeDocumentId,
                        principalTable: "ResumeDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "WorkspaceSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MatchingWeightsJson = table.Column<string>(type: "text", nullable: false),
                    AllowedStageTransitionsJson = table.Column<string>(type: "text", nullable: false),
                    RetentionDays = table.Column<int>(type: "integer", nullable: false),
                    AutoMarkStaleAfterDays = table.Column<int>(type: "integer", nullable: false),
                    PreferInteractionsApi = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResumeDocuments_UploadedAtUtc",
                table: "ResumeDocuments",
                column: "UploadedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_JobPostings_CanonicalKey",
                table: "JobPostings",
                column: "CanonicalKey");

            migrationBuilder.CreateIndex(
                name: "IX_JobPostings_IsSaved_IsDismissed_IsStale",
                table: "JobPostings",
                columns: new[] { "IsSaved", "IsDismissed", "IsStale" });

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_FollowUpAtUtc",
                table: "JobApplications",
                column: "FollowUpAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_ResumeDocumentId",
                table: "JobApplications",
                column: "ResumeDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_Status",
                table: "JobApplications",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_JobApplications_TailoredResumeId",
                table: "JobApplications",
                column: "TailoredResumeId");

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageLogs_CreatedAtUtc",
                table: "AiUsageLogs",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEvents_JobApplicationId_CreatedAtUtc",
                table: "ApplicationEvents",
                columns: new[] { "JobApplicationId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CandidateSuggestions_ResumeDocumentId",
                table: "CandidateSuggestions",
                column: "ResumeDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_CandidateSuggestions_Status",
                table: "CandidateSuggestions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_DiscoveryRuns_StartedAtUtc",
                table: "DiscoveryRuns",
                column: "StartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_FollowUpTasks_IsCompleted_DueAtUtc",
                table: "FollowUpTasks",
                columns: new[] { "IsCompleted", "DueAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_FollowUpTasks_JobApplicationId",
                table: "FollowUpTasks",
                column: "JobApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_InterviewPrepItems_JobApplicationId_Category",
                table: "InterviewPrepItems",
                columns: new[] { "JobApplicationId", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_InterviewPrepItems_JobPostingId",
                table: "InterviewPrepItems",
                column: "JobPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSources_Provider_BoardSlug",
                table: "JobSources",
                columns: new[] { "Provider", "BoardSlug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TailoredResumes_JobPostingId",
                table: "TailoredResumes",
                column: "JobPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_TailoredResumes_SourceResumeDocumentId",
                table: "TailoredResumes",
                column: "SourceResumeDocumentId");

            migrationBuilder.AddForeignKey(
                name: "FK_JobApplications_ResumeDocuments_ResumeDocumentId",
                table: "JobApplications",
                column: "ResumeDocumentId",
                principalTable: "ResumeDocuments",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_JobApplications_TailoredResumes_TailoredResumeId",
                table: "JobApplications",
                column: "TailoredResumeId",
                principalTable: "TailoredResumes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobApplications_ResumeDocuments_ResumeDocumentId",
                table: "JobApplications");

            migrationBuilder.DropForeignKey(
                name: "FK_JobApplications_TailoredResumes_TailoredResumeId",
                table: "JobApplications");

            migrationBuilder.DropTable(
                name: "AiUsageLogs");

            migrationBuilder.DropTable(
                name: "ApplicationEvents");

            migrationBuilder.DropTable(
                name: "CandidateSuggestions");

            migrationBuilder.DropTable(
                name: "DiscoveryRuns");

            migrationBuilder.DropTable(
                name: "FollowUpTasks");

            migrationBuilder.DropTable(
                name: "InterviewPrepItems");

            migrationBuilder.DropTable(
                name: "JobSources");

            migrationBuilder.DropTable(
                name: "TailoredResumes");

            migrationBuilder.DropTable(
                name: "WorkspaceSettings");

            migrationBuilder.DropIndex(
                name: "IX_ResumeDocuments_UploadedAtUtc",
                table: "ResumeDocuments");

            migrationBuilder.DropIndex(
                name: "IX_JobPostings_CanonicalKey",
                table: "JobPostings");

            migrationBuilder.DropIndex(
                name: "IX_JobPostings_IsSaved_IsDismissed_IsStale",
                table: "JobPostings");

            migrationBuilder.DropIndex(
                name: "IX_JobApplications_FollowUpAtUtc",
                table: "JobApplications");

            migrationBuilder.DropIndex(
                name: "IX_JobApplications_ResumeDocumentId",
                table: "JobApplications");

            migrationBuilder.DropIndex(
                name: "IX_JobApplications_Status",
                table: "JobApplications");

            migrationBuilder.DropIndex(
                name: "IX_JobApplications_TailoredResumeId",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "FileSha256",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "IsPrimary",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "ParseSource",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "ParseStatus",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "ParseWarning",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "ParsedProfileJson",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "TargetRole",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "VersionLabel",
                table: "ResumeDocuments");

            migrationBuilder.DropColumn(
                name: "AiMatchAnalysisJson",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "CanonicalKey",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "CanonicalUrl",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "CompensationText",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "DismissReason",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "DismissedAtUtc",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "EmploymentType",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "ExperienceLevel",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "ExpiresAtUtc",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "IsDismissed",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "IsSaved",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "IsStale",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "LastSeenAtUtc",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "LinkStatus",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "MinYearsExperience",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "PreferredSkills",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "RequirementsJson",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "SavedAtUtc",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "WorkMode",
                table: "JobPostings");

            migrationBuilder.DropColumn(
                name: "ApplicationAnswersJson",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "AppliedAtUtc",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "AttachmentsJson",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "CompensationDetails",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "FollowUpAtUtc",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "InterviewAtUtc",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "OutreachDraftsJson",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "RecruiterEmail",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "RecruiterName",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "RecruiterNotes",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "RoleCategory",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "TailoredResumeId",
                table: "JobApplications");

            migrationBuilder.DropColumn(
                name: "AchievementsJson",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "CertificationsJson",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "CurrentCompensation",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "EmploymentTypes",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "GitHubUrl",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "LinkedInUrl",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "PortfolioUrl",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "PreferredJobTitles",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "PreferredWorkModes",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "ProjectsJson",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "SkillDetailsJson",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "WorkAuthorization",
                table: "CandidateProfiles");

            migrationBuilder.AlterColumn<string>(
                name: "StoragePath",
                table: "ResumeDocuments",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000);

            migrationBuilder.AlterColumn<string>(
                name: "ContentType",
                table: "ResumeDocuments",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(150)",
                oldMaxLength: 150);

            migrationBuilder.AlterColumn<string>(
                name: "Source",
                table: "JobPostings",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(60)",
                oldMaxLength: 60);

            migrationBuilder.AlterColumn<List<string>>(
                name: "Skills",
                table: "JobPostings",
                type: "text[]",
                nullable: false,
                oldClrType: typeof(List<string>),
                oldType: "text[]",
                oldDefaultValueSql: "'{}'::text[]");

            migrationBuilder.AlterColumn<string>(
                name: "Location",
                table: "JobPostings",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "ExternalId",
                table: "JobPostings",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "JobApplications",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldDefaultValue: "Preparing");

            migrationBuilder.AlterColumn<string>(
                name: "Summary",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(4000)",
                oldMaxLength: 4000);

            migrationBuilder.AlterColumn<List<string>>(
                name: "Skills",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                oldClrType: typeof(List<string>),
                oldType: "text[]",
                oldDefaultValueSql: "'{}'::text[]");

            migrationBuilder.AlterColumn<string>(
                name: "Phone",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "NoticePeriod",
                table: "CandidateProfiles",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<List<string>>(
                name: "Locations",
                table: "CandidateProfiles",
                type: "text[]",
                nullable: false,
                oldClrType: typeof(List<string>),
                oldType: "text[]",
                oldDefaultValueSql: "'{}'::text[]");

            migrationBuilder.AlterColumn<string>(
                name: "Headline",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "FullName",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "ExpectedSalary",
                table: "CandidateProfiles",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(120)",
                oldMaxLength: 120,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "CandidateProfiles",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(254)",
                oldMaxLength: 254);
        }
    }
}
