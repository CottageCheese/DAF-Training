using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Api.Certificates;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Messaging;

public class CertificateIssuanceProcessorTests : ApiTestBase
{
    private readonly FakeRenderer _renderer = new();
    private readonly FakeStore _store = new();
    private readonly FakeEmail _email = new();

    private CertificateIssuanceProcessor CreateSut() => new(
        Db, UserManager, _renderer, _store, _email,
        NullLogger<CertificateIssuanceProcessor>.Instance, Metrics);

    [Fact]
    public async Task ProcessAsync_IssuesCertificate_WhenPassed()
    {
        var user = await CreateUserAsync("pass@test.local");
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = EventFor(user, training, score: 9, total: 10);

        var result = await CreateSut().ProcessAsync(evt);

        result.Should().Be(CertificateIssuanceResult.Issued);
        _renderer.Calls.Should().Be(1);
        _store.Uploads.Should().HaveCount(1);
        _email.Sends.Should().HaveCount(1);
        var cert = await Db.IssuedCertificates.SingleAsync();
        cert.AttemptId.Should().Be(evt.AttemptId);
        cert.UserEmail.Should().Be(user.Email);
        cert.Percentage.Should().Be(90);
        cert.SerialNumber.Should().StartWith("CERT-");
    }

    [Fact]
    public async Task ProcessAsync_IsIdempotent_WhenAttemptAlreadyIssued()
    {
        var user = await CreateUserAsync("dup@test.local");
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = EventFor(user, training, score: 9, total: 10);

        await CreateSut().ProcessAsync(evt);
        _renderer.Calls.Should().Be(1);

        var second = await CreateSut().ProcessAsync(evt);

        second.Should().Be(CertificateIssuanceResult.AlreadyIssued);
        _renderer.Calls.Should().Be(1);
        _email.Sends.Should().HaveCount(1);
        (await Db.IssuedCertificates.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_SkipsCertificate_WhenBelowThreshold()
    {
        var user = await CreateUserAsync("fail@test.local");
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = EventFor(user, training, score: 3, total: 10);

        var result = await CreateSut().ProcessAsync(evt);

        result.Should().Be(CertificateIssuanceResult.DidNotPass);
        _renderer.Calls.Should().Be(0);
        _store.Uploads.Should().BeEmpty();
        _email.Sends.Should().BeEmpty();
        (await Db.IssuedCertificates.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ProcessAsync_UsesDefaultThreshold_WhenTrainingThresholdNull()
    {
        var user = await CreateUserAsync("default@test.local");
        var training = await SeedTrainingAsync(passingPct: null);
        var evt = EventFor(user, training, score: 7, total: 10);

        var result = await CreateSut().ProcessAsync(evt);

        result.Should().Be(CertificateIssuanceResult.Issued);
    }

    [Fact]
    public async Task ProcessAsync_SkipsCertificate_WhenUserMissing()
    {
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = new TrainingAttemptCompletedEvent
        {
            AttemptId = 999,
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            UserId = "non-existent-user",
            UserDisplayName = "Ghost",
            Score = 10,
            TotalQuestions = 10,
            CompletedAt = DateTime.UtcNow
        };

        var result = await CreateSut().ProcessAsync(evt);

        result.Should().Be(CertificateIssuanceResult.UserMissing);
        _renderer.Calls.Should().Be(0);
        (await Db.IssuedCertificates.CountAsync()).Should().Be(0);
    }

    private async Task<Training> SeedTrainingAsync(int? passingPct)
    {
        var training = new Training
        {
            Title = "Fire Safety",
            Mode = TrainingMode.Training,
            PassingScorePercent = passingPct,
            CreatedAt = DateTime.UtcNow
        };
        Db.Trainings.Add(training);
        await Db.SaveChangesAsync();
        return training;
    }

    private static TrainingAttemptCompletedEvent EventFor(
        ApplicationUser user, Training training, int score, int total) => new()
        {
            AttemptId = Random.Shared.Next(1, 100_000),
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            UserId = user.Id,
            UserDisplayName = user.DisplayName ?? "",
            Score = score,
            TotalQuestions = total,
            CompletedAt = DateTime.UtcNow
        };

    private sealed class FakeRenderer : ICertificateRenderer
    {
        public int Calls { get; private set; }
        public byte[] Render(CertificateRenderModel model)
        {
            Calls++;
            return new byte[] { 0x25, 0x50, 0x44, 0x46 };
        }
    }

    private sealed class FakeStore : ICertificateStore
    {
        public List<(string Name, int Size)> Uploads { get; } = new();
        public Task<Uri> UploadAsync(string blobName, byte[] pdf, CancellationToken ct = default)
        {
            Uploads.Add((blobName, pdf.Length));
            return Task.FromResult(new Uri($"https://blobs.test/{blobName}"));
        }
    }

    private sealed class FakeEmail : IEmailSender
    {
        public List<(string ToEmail, Uri Uri)> Sends { get; } = new();
        public Task SendCertificateEmailAsync(
            string toEmail, string toName, string trainingTitle, Uri certificateUri, CancellationToken ct = default)
        {
            Sends.Add((toEmail, certificateUri));
            return Task.CompletedTask;
        }
    }
}
