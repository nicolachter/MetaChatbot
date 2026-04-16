using MetaChatbot.Interfaces;
using System.Security.Cryptography.X509Certificates;

namespace MetaChatbot.Services
{
    public class MongoCertificateStore : ICertificateStore
    {
        private readonly MongoDbService _mongoDbService;
        private readonly Dictionary<string, X509Certificate2> _cache = new();

        public MongoCertificateStore(MongoDbService mongoDbService)
        {
            _mongoDbService = mongoDbService;
        }

        public async Task PreloadCertificatesAsync()
        {
            var companies = await _mongoDbService.GetAllCompaniesAsync();

            foreach (var company in companies)
            {
                if (string.IsNullOrWhiteSpace(company.PfxCertificateFilePath))
                {
                    Console.WriteLine($"[WARN] Skipping {company.Domain}: No certificate path provided.");
                    continue;
                }

                if (!File.Exists(company.PfxCertificateFilePath))
                {
                    Console.WriteLine($"[ERROR] Certificate file not found for {company.Domain}: {company.PfxCertificateFilePath}");
                    continue;
                }

                try
                {
                    var cert = new X509Certificate2(
                        company.PfxCertificateFilePath,
                        company.PfxCertificatePassword,
                        X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);

                    // Validate basic cert info
                    if (string.IsNullOrEmpty(cert.Subject))
                    {
                        Console.WriteLine($"[WARN] Loaded certificate for {company.Domain}, but subject is empty.");
                    }
                    else
                    {
                        Console.WriteLine($"[INFO] Loaded certificate for {company.Domain}: Subject = {cert.Subject}, Expiry = {cert.NotAfter}");
                    }

                    _cache[company.Domain.ToLowerInvariant()] = cert;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ERROR] Failed to load certificate for {company.Domain}: {ex.Message}");
                }
            }

            Console.WriteLine($"[INFO] Total certificates loaded: {_cache.Count}");
        }


        public X509Certificate2? GetCertificateForDomain(string domain)
        {
            _cache.TryGetValue(domain, out var cert);
            return cert;
        }
    }

}
