using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.Azurite;
using TrainingProject.Api.Certificates;

namespace TrainingProject.Api.Tests.Certificates;

[Trait("Category", "Emulator")]
public class AzureBlobCertificateStoreEmulatorTests : IAsyncLifetime
{
    private AzuriteContainer? _container;
    private BlobContainerClient? _blobContainer;
    private bool _started;

    public async Task InitializeAsync()
    {
        try
        {
            _container = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest").Build();
            await _container.StartAsync();

            var service = new BlobServiceClient(_container.GetConnectionString());
            _blobContainer = service.GetBlobContainerClient("certs-test");
            await _blobContainer.CreateIfNotExistsAsync();
            _started = true;
        }
        catch
        {
            _started = false;
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }

    [SkippableFact]
    public async Task UploadAsync_PersistsBlob_AndReturnsSasUri()
    {
        Skip.IfNot(_started, "Azurite emulator unavailable");

        var store = new AzureBlobCertificateStore(
            _blobContainer!, NullLogger<AzureBlobCertificateStore>.Instance);
        var pdf = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34 }; // "%PDF-1.4"
        var name = $"cert-{Guid.NewGuid():N}.pdf";

        var uri = await store.UploadAsync(name, pdf);

        uri.Should().NotBeNull();
        uri.Query.Should().Contain("sig=", "SAS signature expected");
        uri.Query.Should().Contain("se=", "SAS expiry expected");

        var blob = _blobContainer!.GetBlobClient(name);
        (await blob.ExistsAsync()).Value.Should().BeTrue();

        var props = await blob.GetPropertiesAsync();
        props.Value.ContentType.Should().Be("application/pdf");

        using var ms = new MemoryStream();
        await blob.DownloadToAsync(ms);
        ms.ToArray().Should().Equal(pdf);
    }

    [SkippableFact]
    public async Task UploadAsync_SameBlobName_OverwritesExisting()
    {
        Skip.IfNot(_started, "Azurite emulator unavailable");

        var store = new AzureBlobCertificateStore(
            _blobContainer!, NullLogger<AzureBlobCertificateStore>.Instance);
        var name = $"overwrite-{Guid.NewGuid():N}.pdf";

        await store.UploadAsync(name, new byte[] { 1, 2, 3 });
        await store.UploadAsync(name, new byte[] { 9, 9, 9, 9 });

        var blob = _blobContainer!.GetBlobClient(name);
        using var ms = new MemoryStream();
        await blob.DownloadToAsync(ms);
        ms.ToArray().Should().Equal(new byte[] { 9, 9, 9, 9 });
    }
}
