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
        System.Text.Encoding.ASCII.GetString(bytes, 0, 4).Should().Be("%PDF");
    }
}
