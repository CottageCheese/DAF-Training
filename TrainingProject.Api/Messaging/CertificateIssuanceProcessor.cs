using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TrainingProject.Api.Certificates;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Domain.Observability;

namespace TrainingProject.Api.Messaging;

public enum CertificateIssuanceResult
{
    Issued,
    AlreadyIssued,
    DidNotPass,
    UserMissing
}

public sealed class CertificateIssuanceProcessor
{
    private const int DefaultPassingScorePercent = 70;

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ICertificateRenderer _renderer;
    private readonly ICertificateStore _store;
    private readonly IEmailSender _email;
    private readonly ILogger<CertificateIssuanceProcessor> _logger;
    private readonly TrainingMetrics _metrics;

    public CertificateIssuanceProcessor(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        ICertificateRenderer renderer,
        ICertificateStore store,
        IEmailSender email,
        ILogger<CertificateIssuanceProcessor> logger,
        TrainingMetrics metrics)
    {
        _db = db;
        _userManager = userManager;
        _renderer = renderer;
        _store = store;
        _email = email;
        _logger = logger;
        _metrics = metrics;
    }

    public async Task<CertificateIssuanceResult> ProcessAsync(
        TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
    {
        var activity = Activity.Current;
        activity?.SetTag(ObservabilityTags.AttemptId, evt.AttemptId);
        activity?.SetTag(ObservabilityTags.TrainingId, evt.TrainingId);

        if (await _db.IssuedCertificates.AnyAsync(c => c.AttemptId == evt.AttemptId, ct))
        {
            activity?.SetTag(ObservabilityTags.CertificateOutcome, nameof(CertificateIssuanceResult.AlreadyIssued));
            _logger.LogInformation(
                "Certificate already issued for attempt {AttemptId}; skipping", evt.AttemptId);
            return CertificateIssuanceResult.AlreadyIssued;
        }

        var passingThreshold = await _db.Trainings
            .Where(t => t.Id == evt.TrainingId)
            .Select(t => t.PassingScorePercent)
            .FirstOrDefaultAsync(ct)
            ?? DefaultPassingScorePercent;

        var pct = evt.TotalQuestions > 0 ? (double)evt.Score / evt.TotalQuestions * 100 : 0;

        if (pct < passingThreshold)
        {
            activity?.SetTag(ObservabilityTags.CertificateOutcome, nameof(CertificateIssuanceResult.DidNotPass));
            _logger.LogInformation(
                "Attempt {AttemptId} did not pass ({Pct:F1}% < {Threshold}%); no certificate issued",
                evt.AttemptId, pct, passingThreshold);
            return CertificateIssuanceResult.DidNotPass;
        }

        var user = await _userManager.FindByIdAsync(evt.UserId);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            activity?.SetTag(ObservabilityTags.CertificateOutcome, nameof(CertificateIssuanceResult.UserMissing));
            _logger.LogWarning(
                "User {UserId} not found or missing email; cannot issue certificate for attempt {AttemptId}",
                evt.UserId, evt.AttemptId);
            return CertificateIssuanceResult.UserMissing;
        }

        var issuedAt = DateTime.UtcNow;
        var serial = $"CERT-{issuedAt:yyyy}-{evt.AttemptId:D8}";

        var renderStart = Stopwatch.GetTimestamp();
        var pdf = _renderer.Render(new CertificateRenderModel(
            serial, evt.UserDisplayName, evt.TrainingTitle,
            evt.Score, evt.TotalQuestions, pct, issuedAt));
        _metrics.RecordCertificateRenderDuration(Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds);

        var blobUri = await _store.UploadAsync($"{serial}.pdf", pdf, ct);

        await _email.SendCertificateEmailAsync(
            user.Email, evt.UserDisplayName, evt.TrainingTitle, blobUri, ct);

        _db.IssuedCertificates.Add(new IssuedCertificate
        {
            AttemptId = evt.AttemptId,
            TrainingId = evt.TrainingId,
            TrainingTitle = evt.TrainingTitle,
            UserId = evt.UserId,
            UserDisplayName = evt.UserDisplayName,
            UserEmail = user.Email,
            Score = evt.Score,
            TotalQuestions = evt.TotalQuestions,
            Percentage = pct,
            SerialNumber = serial,
            BlobUri = blobUri.ToString(),
            IssuedAt = issuedAt
        });
        await _db.SaveChangesAsync(ct);

        activity?.SetTag(ObservabilityTags.CertificateSerial, serial);
        activity?.SetTag(ObservabilityTags.CertificateOutcome, nameof(CertificateIssuanceResult.Issued));
        _logger.LogInformation(
            "Issued certificate {Serial} for attempt {AttemptId} to {Email}",
            serial, evt.AttemptId, user.Email);
        _metrics.RecordCertificateIssued(evt.TrainingTitle);
        return CertificateIssuanceResult.Issued;
    }
}
