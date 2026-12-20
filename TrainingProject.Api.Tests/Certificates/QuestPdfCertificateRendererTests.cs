using TrainingProject.Api.Certificates;

namespace TrainingProject.Api.Tests.Certificates;

public class QuestPdfCertificateRendererTests
{
    static QuestPdfCertificateRendererTests()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
    }

    [Fact]
    public void Render_ProducesNonEmptyPdf()
    {
        var sut = new QuestPdfCertificateRenderer();
        var model = new CertificateRenderModel(
            SerialNumber: "CERT-2026-00000042",
            UserDisplayName: "Jane Doe",
            TrainingTitle: "Fire Safety",
            Score: 9,
            TotalQuestions: 10,
            Percentage: 90.0,
            IssuedAt: new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc));

        var bytes = sut.Render(model);

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(bytes, 0, 5).Should().Be("%PDF-");

        var tailStart = Math.Max(0, bytes.Length - 32);
        var tail = System.Text.Encoding.ASCII.GetString(bytes, tailStart, bytes.Length - tailStart);
        tail.Should().Contain("%%EOF");
    }

    [Fact]
    public void Render_HandlesLongStrings_WithoutThrowing()
    {
        var sut = new QuestPdfCertificateRenderer();
        var model = new CertificateRenderModel(
            SerialNumber: new string('S', 50),
            UserDisplayName: new string('N', 200),
            TrainingTitle: new string('T', 300),
            Score: 100,
            TotalQuestions: 100,
            Percentage: 100.0,
            IssuedAt: DateTime.UtcNow);

        var act = () => sut.Render(model);

        act.Should().NotThrow();
    }

    [Fact]
    public void Render_FailingScore_StillProducesPdf()
    {
        var sut = new QuestPdfCertificateRenderer();
        var model = new CertificateRenderModel(
            SerialNumber: "CERT-FAIL-1",
            UserDisplayName: "Bob",
            TrainingTitle: "T",
            Score: 2,
            TotalQuestions: 10,
            Percentage: 20.0,
            IssuedAt: DateTime.UtcNow);

        var bytes = sut.Render(model);

        bytes.Length.Should().BeGreaterThan(1000);
    }
}
