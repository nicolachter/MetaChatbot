using System.Security.Cryptography.X509Certificates;

namespace MetaChatbot.Interfaces
{
    public interface ICertificateStore
    {
        X509Certificate2 GetCertificateForDomain(string domain);
        Task PreloadCertificatesAsync();
    }
}
