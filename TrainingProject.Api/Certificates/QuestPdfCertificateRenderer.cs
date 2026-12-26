using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace TrainingProject.Api.Certificates;

public sealed class QuestPdfCertificateRenderer : ICertificateRenderer
{
    public byte[] Render(CertificateRenderModel model)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(14).FontColor(Colors.Grey.Darken4));

                page.Content().Border(2).BorderColor(Colors.Blue.Darken3).Padding(20).Column(col =>
                {
                    col.Spacing(18);

                    col.Item().AlignCenter().Text("CERTIFICATE OF COMPLETION")
                        .FontSize(32).Bold().FontColor(Colors.Blue.Darken3);

                    col.Item().AlignCenter().Text("DAF Training")
                        .FontSize(16).FontColor(Colors.Grey.Darken2);

                    col.Item().PaddingTop(20).AlignCenter().Text("This certifies that")
                        .FontSize(16);

                    col.Item().AlignCenter().Text(model.UserDisplayName)
                        .FontSize(28).Bold().FontColor(Colors.Grey.Darken4);

                    col.Item().AlignCenter().Text("has successfully completed the training")
                        .FontSize(16);

                    col.Item().AlignCenter().Text(model.TrainingTitle)
                        .FontSize(22).SemiBold().FontColor(Colors.Blue.Darken2);

                    col.Item().AlignCenter().Text(
                        $"Score: {model.Score}/{model.TotalQuestions} ({model.Percentage:F1}%)")
                        .FontSize(16);

                    col.Item().PaddingTop(30).Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(text =>
                            {
                                text.Span("Issued: ").SemiBold();
                                text.Span(model.IssuedAt.ToString("dd MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
                            });
                            c.Item().Text(text =>
                            {
                                text.Span("Certificate No.: ").SemiBold();
                                text.Span(model.SerialNumber);
                            });
                        });

                        row.RelativeItem().AlignRight().Column(c =>
                        {
                            c.Item().Text("DAF Training Platform").Italic();
                        });
                    });
                });
            });
        }).GeneratePdf();
    }
}
