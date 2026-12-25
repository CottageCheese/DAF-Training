using Microsoft.EntityFrameworkCore;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Messaging;

public sealed class TrainingCompletionProcessor
{
    private const int DefaultPassingScorePercent = 70;

    private readonly ApplicationDbContext _db;
    private readonly ILogger<TrainingCompletionProcessor> _logger;

    public TrainingCompletionProcessor(
        ApplicationDbContext db,
        ILogger<TrainingCompletionProcessor> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<TrainingAuditLog> ProcessAsync(
        TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
    {
        var pct = evt.TotalQuestions > 0 ? (double)evt.Score / evt.TotalQuestions * 100 : 0;

        // Log the stable UserId (AspNet Identity GUID), not UserDisplayName —
        // this line fans out to OTLP / Azure Monitor via the logger provider,
        // and DisplayName is PII. The TrainingAuditLog SQL row below keeps the
        // readable display name for operator review.
        _logger.LogInformation(
            "RESULT NOTIFICATION — user={UserId} completed '{Training}': {Score}/{Total} ({Pct:F1}%)",
            evt.UserId, evt.TrainingTitle, evt.Score, evt.TotalQuestions, pct);

        var passingThreshold = await _db.Trainings
            .Where(q => q.Id == evt.TrainingId)
            .Select(q => q.PassingScorePercent)
            .FirstOrDefaultAsync(ct)
            ?? DefaultPassingScorePercent;

        var audit = new TrainingAuditLog
        {
            AttemptId = evt.AttemptId,
            TrainingId = evt.TrainingId,
            TrainingTitle = evt.TrainingTitle,
            UserId = evt.UserId,
            UserDisplayName = evt.UserDisplayName,
            Score = evt.Score,
            TotalQuestions = evt.TotalQuestions,
            Percentage = pct,
            Passed = pct >= passingThreshold,
            CompletedAt = evt.CompletedAt,
            RecordedAt = DateTime.UtcNow
        };

        _db.TrainingAuditLogs.Add(audit);
        try
        {
            await _db.SaveChangesAsync(ct);
            return audit;
        }
        catch (DbUpdateException)
        {
            var existing = await _db.TrainingAuditLogs.AsNoTracking()
                .FirstOrDefaultAsync(a => a.AttemptId == evt.AttemptId, ct);
            if (existing is null) throw;
            _logger.LogInformation(
                "Audit log for attempt {AttemptId} already recorded; treating redelivery as success",
                evt.AttemptId);
            return existing;
        }
    }
}
