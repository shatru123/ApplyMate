using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed class AppDbContext : DbContext
{
    private readonly WorkspaceContext _workspaceContext;

    public AppDbContext(DbContextOptions<AppDbContext> options, WorkspaceContext? workspaceContext = null)
        : base(options)
    {
        _workspaceContext = workspaceContext ?? new WorkspaceContext();
    }

    public override int SaveChanges()
    {
        ApplyWorkspaceOwnership();
        return base.SaveChanges();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWorkspaceOwnership();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyWorkspaceOwnership();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyWorkspaceOwnership();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ApplyWorkspaceOwnership()
    {
        // Snapshot entries because candidate profile/settings use a composite primary key
        // with WorkspaceId. EF does not allow key mutation after tracking, even for Added
        // entities, so those entries are safely reattached with the resolved workspace key.
        var entries = ChangeTracker.Entries<IWorkspaceOwned>().ToList();
        foreach (var entry in entries)
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.WorkspaceId == _workspaceContext.WorkspaceId)
                    continue;

                var metadata = entry.Metadata.FindProperty(nameof(IWorkspaceOwned.WorkspaceId));
                var isKeyProperty = metadata is not null && metadata.IsPrimaryKey();
                if (isKeyProperty)
                {
                    var entity = entry.Entity;
                    entry.State = EntityState.Detached;
                    entity.WorkspaceId = _workspaceContext.WorkspaceId;
                    Entry(entity).State = EntityState.Added;
                }
                else
                {
                    // Never trust a WorkspaceId supplied by a client or imported backup.
                    entry.Entity.WorkspaceId = _workspaceContext.WorkspaceId;
                }
            }
            else if (entry.State is EntityState.Modified or EntityState.Deleted &&
                     entry.Entity.WorkspaceId != _workspaceContext.WorkspaceId)
            {
                throw new InvalidOperationException("Cross-workspace data modification was blocked.");
            }
        }
    }
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
    public DbSet<CandidateProfile> CandidateProfiles => Set<CandidateProfile>();
    public DbSet<CandidateSuggestion> CandidateSuggestions => Set<CandidateSuggestion>();
    public DbSet<ResumeDocument> ResumeDocuments => Set<ResumeDocument>();
    public DbSet<TailoredResume> TailoredResumes => Set<TailoredResume>();
    public DbSet<JobSource> JobSources => Set<JobSource>();
    public DbSet<DiscoveryRun> DiscoveryRuns => Set<DiscoveryRun>();
    public DbSet<JobPosting> JobPostings => Set<JobPosting>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();
    public DbSet<ApplicationEvent> ApplicationEvents => Set<ApplicationEvent>();
    public DbSet<FollowUpTask> FollowUpTasks => Set<FollowUpTask>();
    public DbSet<InterviewPrepItem> InterviewPrepItems => Set<InterviewPrepItem>();
    public DbSet<WorkspaceSettings> WorkspaceSettings => Set<WorkspaceSettings>();
    public DbSet<AiUsageLog> AiUsageLogs => Set<AiUsageLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var isPostgreSql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

        modelBuilder.Entity<Workspace>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200);
        });

        modelBuilder.Entity<UserAccount>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
            e.HasIndex(x => x.WorkspaceId);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.NormalizedEmail).HasMaxLength(254);
            e.Property(x => x.PasswordHash).HasMaxLength(500);
            e.Property(x => x.ExtensionApiKeyHash).HasMaxLength(64);
            e.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CandidateProfile>(e =>
        {
            e.HasKey(x => new { x.WorkspaceId, x.Id });
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Phone).HasMaxLength(50);
            e.Property(x => x.Headline).HasMaxLength(300);
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.NoticePeriod).HasMaxLength(100);
            e.Property(x => x.ExpectedSalary).HasMaxLength(120);
            e.Property(x => x.CurrentCompensation).HasMaxLength(120);
            e.Property(x => x.WorkAuthorization).HasMaxLength(200);
            e.Property(x => x.LinkedInUrl).HasMaxLength(500);
            e.Property(x => x.GitHubUrl).HasMaxLength(500);
            e.Property(x => x.PortfolioUrl).HasMaxLength(500);
            e.Property(x => x.SkillDetailsJson).HasDefaultValue("[]");
            e.Property(x => x.ProjectsJson).HasDefaultValue("[]");
            e.Property(x => x.AchievementsJson).HasDefaultValue("[]");
            e.Property(x => x.CertificationsJson).HasDefaultValue("[]");
            if (isPostgreSql)
            {
                e.Property(x => x.Skills).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
                e.Property(x => x.Locations).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
                e.Property(x => x.PreferredWorkModes).HasColumnType("text[]").HasDefaultValueSql("ARRAY['Remote']::text[]");
                e.Property(x => x.PreferredJobTitles).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
                e.Property(x => x.EmploymentTypes).HasColumnType("text[]").HasDefaultValueSql("ARRAY['Full-time']::text[]");
            }
        });

        modelBuilder.Entity<CandidateSuggestion>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => x.Status);
            e.Property(x => x.FieldName).HasMaxLength(100);
            e.Property(x => x.Rationale).HasMaxLength(1000);
            e.Property(x => x.ConfidenceNote).HasMaxLength(500);
            e.Property(x => x.Status).HasMaxLength(32);
            e.HasOne<ResumeDocument>()
                .WithMany()
                .HasForeignKey(x => x.ResumeDocumentId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ResumeDocument>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => x.UploadedAtUtc);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.StoragePath).HasMaxLength(1000);
            e.Property(x => x.ContentType).HasMaxLength(150);
            e.Property(x => x.VersionLabel).HasMaxLength(120).HasDefaultValue("Uploaded Resume");
            e.Property(x => x.TargetRole).HasMaxLength(200);
            e.Property(x => x.ParseStatus).HasMaxLength(40).HasDefaultValue("Completed");
            e.Property(x => x.ParseSource).HasMaxLength(40).HasDefaultValue("Fallback");
            e.Property(x => x.ParseWarning).HasMaxLength(1000);
            e.Property(x => x.ParsedProfileJson).HasDefaultValue("{}");
            e.Property(x => x.FileSha256).HasMaxLength(64).HasDefaultValue("");
        });

        modelBuilder.Entity<TailoredResume>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => x.JobPostingId);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.TargetRole).HasMaxLength(300);
            e.Property(x => x.Company).HasMaxLength(300);
            e.HasOne(x => x.JobPosting)
                .WithMany()
                .HasForeignKey(x => x.JobPostingId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ResumeDocument>()
                .WithMany()
                .HasForeignKey(x => x.SourceResumeDocumentId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<JobSource>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => new { x.WorkspaceId, x.Provider, x.BoardSlug }).IsUnique();
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.BoardSlug).HasMaxLength(120);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.DefaultKeywords).HasMaxLength(300);
            e.Property(x => x.LastSyncStatus).HasMaxLength(40);
            e.Property(x => x.LastError).HasMaxLength(1000);
        });

        modelBuilder.Entity<DiscoveryRun>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => x.StartedAtUtc);
            e.Property(x => x.Status).HasMaxLength(40);
        });

        modelBuilder.Entity<JobPosting>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => new { x.WorkspaceId, x.ExternalId }).IsUnique();
            e.HasIndex(x => x.CanonicalKey);
            e.HasIndex(x => new { x.IsSaved, x.IsDismissed, x.IsStale });
            e.Property(x => x.ExternalId).HasMaxLength(300);
            e.Property(x => x.Source).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(500);
            e.Property(x => x.Company).HasMaxLength(300);
            e.Property(x => x.Location).HasMaxLength(300);
            e.Property(x => x.Url).HasMaxLength(2048);
            e.Property(x => x.CanonicalKey).HasMaxLength(400).HasDefaultValue("");
            e.Property(x => x.CanonicalUrl).HasMaxLength(2048).HasDefaultValue("");
            e.Property(x => x.WorkMode).HasMaxLength(40).HasDefaultValue("Unknown");
            e.Property(x => x.EmploymentType).HasMaxLength(60).HasDefaultValue("Full-time");
            e.Property(x => x.ExperienceLevel).HasMaxLength(60).HasDefaultValue("Unspecified");
            e.Property(x => x.CompensationText).HasMaxLength(200);
            e.Property(x => x.RequirementsJson).HasDefaultValue("{}");
            e.Property(x => x.DismissReason).HasMaxLength(300);
            e.Property(x => x.LinkStatus).HasMaxLength(40).HasDefaultValue("Valid");
            if (isPostgreSql)
            {
                e.Property(x => x.LastSeenAtUtc).HasDefaultValueSql("CURRENT_TIMESTAMP");
                e.Property(x => x.Skills).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
                e.Property(x => x.PreferredSkills).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
            }
        });

        modelBuilder.Entity<JobApplication>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => new { x.WorkspaceId, x.JobPostingId }).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.FollowUpAtUtc);
            e.Property(x => x.Status).HasMaxLength(50).HasDefaultValue("Preparing");
            e.Property(x => x.RecruiterName).HasMaxLength(200);
            e.Property(x => x.RecruiterEmail).HasMaxLength(254);
            e.Property(x => x.RecruiterNotes).HasMaxLength(1000);
            e.Property(x => x.CompensationDetails).HasMaxLength(300);
            e.Property(x => x.RoleCategory).HasMaxLength(120);
            e.Property(x => x.ApplicationAnswersJson).HasDefaultValue("[]");
            e.Property(x => x.OutreachDraftsJson).HasDefaultValue("[]");
            e.Property(x => x.AttachmentsJson).HasDefaultValue("[]");
            e.HasOne(x => x.JobPosting)
                .WithMany()
                .HasForeignKey(x => x.JobPostingId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ResumeDocument>()
                .WithMany()
                .HasForeignKey(x => x.ResumeDocumentId)
                .OnDelete(DeleteBehavior.SetNull);
            e.HasOne<TailoredResume>()
                .WithMany()
                .HasForeignKey(x => x.TailoredResumeId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ApplicationEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => new { x.JobApplicationId, x.CreatedAtUtc });
            e.Property(x => x.EventType).HasMaxLength(60);
            e.Property(x => x.FromStage).HasMaxLength(50);
            e.Property(x => x.ToStage).HasMaxLength(50);
            e.Property(x => x.Summary).HasMaxLength(1000);
            e.HasOne<JobApplication>()
                .WithMany()
                .HasForeignKey(x => x.JobApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FollowUpTask>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => new { x.IsCompleted, x.DueAtUtc });
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasOne<JobApplication>()
                .WithMany()
                .HasForeignKey(x => x.JobApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InterviewPrepItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => new { x.JobApplicationId, x.Category });
            e.HasIndex(x => x.JobPostingId);
            e.Property(x => x.Category).HasMaxLength(50);
            e.Property(x => x.Question).HasMaxLength(2000);
            e.HasOne<JobApplication>()
                .WithMany()
                .HasForeignKey(x => x.JobApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<JobPosting>()
                .WithMany()
                .HasForeignKey(x => x.JobPostingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkspaceSettings>(e =>
        {
            e.HasKey(x => new { x.WorkspaceId, x.Id });
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
        });

        modelBuilder.Entity<AiUsageLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasQueryFilter(x => x.WorkspaceId == _workspaceContext.WorkspaceId);
            e.HasIndex(x => x.CreatedAtUtc);
            e.Property(x => x.Workflow).HasMaxLength(80);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.ApiEndpoint).HasMaxLength(80);
            e.Property(x => x.ErrorCategory).HasMaxLength(80);
        });
    }
}
