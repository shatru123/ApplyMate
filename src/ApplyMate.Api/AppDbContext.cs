using Microsoft.EntityFrameworkCore;

namespace ApplyMate.Api;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<CandidateProfile> CandidateProfiles => Set<CandidateProfile>();
    public DbSet<ResumeDocument> ResumeDocuments => Set<ResumeDocument>();
    public DbSet<JobPosting> JobPostings => Set<JobPosting>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CandidateProfile>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Skills).HasColumnType("text[]");
            e.Property(x => x.Locations).HasColumnType("text[]");
        });
        modelBuilder.Entity<JobPosting>(e =>
        {
            e.HasIndex(x => x.ExternalId).IsUnique();
            e.Property(x => x.Skills).HasColumnType("text[]");
            e.Property(x => x.Title).HasMaxLength(500);
            e.Property(x => x.Company).HasMaxLength(300);
            e.Property(x => x.Url).HasMaxLength(2048);
        });
        modelBuilder.Entity<JobApplication>(e =>
        {
            e.HasIndex(x => x.JobPostingId).IsUnique();
            e.HasOne(x => x.JobPosting).WithMany().HasForeignKey(x => x.JobPostingId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ResumeDocument>(e => e.Property(x => x.FileName).HasMaxLength(255));
    }
}
