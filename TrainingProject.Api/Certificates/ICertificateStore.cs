namespace TrainingProject.Api.Certificates;

public interface ICertificateStore
{
    Task<Uri> UploadAsync(string blobName, byte[] pdf, CancellationToken ct = default);
}
