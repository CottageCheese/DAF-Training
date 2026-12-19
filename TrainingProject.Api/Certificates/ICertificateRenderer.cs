namespace TrainingProject.Api.Certificates;

public interface ICertificateRenderer
{
    byte[] Render(CertificateRenderModel model);
}
