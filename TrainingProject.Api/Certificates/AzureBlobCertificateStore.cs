using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

namespace TrainingProject.Api.Certificates;

public sealed class AzureBlobCertificateStore : ICertificateStore
{
    private static readonly TimeSpan SasExpiry = TimeSpan.FromDays(7);

    private readonly BlobContainerClient _container;
    private readonly ILogger<AzureBlobCertificateStore> _logger;

    public AzureBlobCertificateStore(BlobContainerClient container, ILogger<AzureBlobCertificateStore> logger)
    {
        _container = container;
        _logger = logger;
    }

    public async Task<Uri> UploadAsync(string blobName, byte[] pdf, CancellationToken ct = default)
    {
        var blob = _container.GetBlobClient(blobName);

        using var stream = new MemoryStream(pdf);
        await blob.UploadAsync(stream, new BlobHttpHeaders { ContentType = "application/pdf" }, cancellationToken: ct);

        if (!blob.CanGenerateSasUri)
        {
            _logger.LogWarning(
                "Blob client cannot generate SAS (likely not using account key / shared key cred). Returning raw URI for {Blob}",
                blobName);
            return blob.Uri;
        }

        var sas = blob.GenerateSasUri(BlobSasPermissions.Read, DateTimeOffset.UtcNow.Add(SasExpiry));
        _logger.LogInformation("Uploaded certificate {Blob} to {Container}; SAS valid for {Days} days",
            blobName, _container.Name, SasExpiry.TotalDays);
        return sas;
    }
}
