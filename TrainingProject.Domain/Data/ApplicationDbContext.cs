using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Domain.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Training> Trainings => Set<Training>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<Answer> Answers => Set<Answer>();
    public DbSet<TrainingAttempt> TrainingAttempts => Set<TrainingAttempt>();
    public DbSet<TrainingAttemptAnswer> TrainingAttemptAnswers => Set<TrainingAttemptAnswer>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<TrainingAuditLog> TrainingAuditLogs => Set<TrainingAuditLog>();
    public DbSet<IssuedCertificate> IssuedCertificates => Set<IssuedCertificate>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<AdminActionAuditLog> AdminActionAuditLogs => Set<AdminActionAuditLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Training>(e =>
        {
            e.Property(q => q.Title).HasMaxLength(200).IsRequired();
            e.Property(q => q.Description).HasMaxLength(1000);
            e.Property(q => q.CreatedByUserId).HasMaxLength(450);
            e.Property(q => q.CreatedByEmail).HasMaxLength(256);
            e.HasIndex(q => q.PublishedAt);
        });

        builder.Entity<Question>(e =>
        {
            e.Property(q => q.Text).HasMaxLength(1000).IsRequired();
            e.HasOne(q => q.Training)
                .WithMany(training => training.Questions)
                .HasForeignKey(q => q.TrainingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Answer>(e =>
        {
            e.Property(a => a.Text).HasMaxLength(500).IsRequired();
            e.HasOne(a => a.Question)
                .WithMany(q => q.Answers)
                .HasForeignKey(a => a.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.DisplayName).HasMaxLength(50).IsRequired();
            e.HasIndex(u => u.DisplayName).IsUnique();
        });

        builder.Entity<TrainingAttempt>(e =>
        {
            e.HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Training)
                .WithMany(q => q.Attempts)
                .HasForeignKey(a => a.TrainingId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => a.CompletedAt);
        });

        builder.Entity<TrainingAttemptAnswer>(e =>
        {
            e.HasOne(a => a.Attempt)
                .WithMany(qa => qa.AttemptAnswers)
                .HasForeignKey(a => a.AttemptId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Question)
                .WithMany()
                .HasForeignKey(a => a.QuestionId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.SelectedAnswer)
                .WithMany()
                .HasForeignKey(a => a.SelectedAnswerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TrainingAuditLog>(e =>
        {
            e.Property(a => a.TrainingTitle).HasMaxLength(200).IsRequired();
            e.Property(a => a.UserId).HasMaxLength(450).IsRequired();
            e.Property(a => a.UserDisplayName).HasMaxLength(50).IsRequired();
            e.HasIndex(a => a.AttemptId).IsUnique();
        });

        builder.Entity<IssuedCertificate>(e =>
        {
            e.Property(c => c.TrainingTitle).HasMaxLength(200).IsRequired();
            e.Property(c => c.UserId).HasMaxLength(450).IsRequired();
            e.Property(c => c.UserDisplayName).HasMaxLength(50).IsRequired();
            e.Property(c => c.UserEmail).HasMaxLength(256).IsRequired();
            e.Property(c => c.SerialNumber).HasMaxLength(40).IsRequired();
            e.Property(c => c.BlobUri).HasMaxLength(2048).IsRequired();
            e.HasIndex(c => c.AttemptId).IsUnique();
            e.HasIndex(c => c.SerialNumber).IsUnique();
        });

        builder.Entity<OutboxMessage>(e =>
        {
            e.Property(o => o.EventType).HasMaxLength(100).IsRequired();
            e.Property(o => o.Payload).IsRequired();
            e.Property(o => o.LastError).HasMaxLength(2000);
            e.HasIndex(o => new { o.ProcessedAt, o.CreatedAt });
            e.HasIndex(o => new { o.ClaimedBy, o.ProcessedAt });
            e.HasIndex(o => o.ClaimedUntil);
        });

        builder.Entity<AdminActionAuditLog>(e =>
        {
            e.Property(a => a.UserId).HasMaxLength(450).IsRequired();
            e.Property(a => a.UserName).HasMaxLength(256).IsRequired();
            e.Property(a => a.Action).HasMaxLength(100).IsRequired();
            e.Property(a => a.Target).HasMaxLength(500);
            e.Property(a => a.Notes).HasMaxLength(2000);
            e.HasIndex(a => a.OccurredAt);
            e.HasIndex(a => new { a.UserId, a.OccurredAt });
        });

        builder.Entity<RefreshToken>(e =>
        {
            e.Property(r => r.TokenHash).HasMaxLength(64).IsRequired();
            e.Property(r => r.UserId).IsRequired();
            e.Property(r => r.ReplacedByTokenHash).HasMaxLength(64);
            e.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(r => r.TokenHash).IsUnique();
            e.HasIndex(r => r.UserId);
            e.Ignore(r => r.IsExpired);
            e.Ignore(r => r.IsRevoked);
            e.Ignore(r => r.IsUsed);
            e.Ignore(r => r.IsActive);
        });
    }
}
