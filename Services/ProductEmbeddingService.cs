using Newtonsoft.Json;
using OfficeOpenXml;
using static WhatsAppChatbot.Controllers.MetaController;
using System.Text.Json;
using System.Text;
using WhatsAppChatbot.Settings;
using MetaChatbot.Services;
using MetaChatbot.Models;
using static MetaChatbot.Models.Company;
using System.Collections.Concurrent;

public class ProductEmbeddingService
{
    internal class EmbeddedProduct
    {
        public Product Product { get; set; }
        public float[] Embedding { get; set; }
    }

    private readonly RootSettings _RootSettings;
    static int MAXRELEVANTPRODUCTS = 5;
    private MongoDbService _mongoDbService;
    private static List<Product> productList;  // List to hold product details
    private static readonly ConcurrentDictionary<string, List<EmbeddedProduct>> _embeddedProductsByCompany = new();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _embeddingLocks = new();
    private static readonly ConcurrentDictionary<string, string> _embeddingStatus = new();

    public ProductEmbeddingService(RootSettings settings, MongoDbService mongoDbService)
    {
        _RootSettings = settings;
        _mongoDbService = mongoDbService;
    }

    //TODO: make this work for multipple companies!
    public async Task InitializeEmbeddingsForAllCompaniesAsync()
    {
        var companies = await _mongoDbService.GetAllCompaniesAsync();
        if (companies == null || companies.Count == 0)
        {
            Console.WriteLine("No companies found.");
            return;
        }

        var semaphore = new SemaphoreSlim(3); // Limit concurrency
        var tasks = companies.Select(async company =>
        {
            await semaphore.WaitAsync();
            try
            {
                await InitializeEmbeddingsForCompanyAsync(company);
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);
    }

    public async Task InitializeEmbeddingsForCompanyAsync(Company company)
    {
        string companyId = company.CompanyId.ToString();
        var semaphore = _embeddingLocks.GetOrAdd(companyId, _ => new SemaphoreSlim(1, 1));

        if (!_embeddingStatus.TryAdd(companyId, "InProgress"))
        {
            Console.WriteLine($"Embedding for company {company.CompanyName} is already in progress.");
            return;
        }

        await semaphore.WaitAsync();
        try
        {
            Console.WriteLine($"Starting embedding initialization for company: {company.CompanyName}");

            var productList = await _mongoDbService.LoadProductsAsync(company);

            if (productList.Count == 0)
            {
                Console.WriteLine("No products found for embedding.");
                return;
            }

            string embeddingsPath = Path.Combine("embeddings", $"{companyId}_embedded_products.json");
            Directory.CreateDirectory(Path.GetDirectoryName(embeddingsPath)!);

            bool shouldGenerate = true;

            if (File.Exists(embeddingsPath))
            {
                try
                {
                    string json = await File.ReadAllTextAsync(embeddingsPath);
                    var existing = System.Text.Json.JsonSerializer.Deserialize<List<EmbeddedProduct>>(json,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    if (existing != null)
                    {
                        var existingIds = new HashSet<string>(existing.Select(e => e.Product.Id));
                        bool allMatch = productList.All(p => existingIds.Contains(p.Id)) && productList.Count == existing.Count;

                        if (allMatch)
                        {
                            Console.WriteLine("Existing embeddings are up to date.");
                            _embeddedProductsByCompany[companyId] = existing; //assign loaded data here
                            shouldGenerate = false;
                        }
                        else
                        {
                            Console.WriteLine("Mismatch in product IDs. Regenerating embeddings.");
                        }
                    }
                    else
                    {
                        Console.WriteLine("Invalid embedding data. Regenerating.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to read embeddings file. Regenerating. Error: {ex.Message}");
                }
            }

            if (shouldGenerate)
            {
                Console.WriteLine("Generating embeddings...");
                var embeddedProducts = new List<EmbeddedProduct>(); //create only when needed

                int total = productList.Count;
                int barLength = 30;

                for (int i = 0; i < total; i++)
                {
                    var p = productList[i];
                    string input = $"{p.Name}, {p.Description}, {p.Category}, {p.SubCategory}, {p.Price}, {p.Link}";
                    var embedding = await GetEmbedding(input);

                    if (embedding != null)
                        embeddedProducts.Add(new EmbeddedProduct { Product = p, Embedding = embedding });

                    double percent = (double)(i + 1) / total;
                    int filled = (int)(percent * barLength);
                    int empty = barLength - filled;
                    string progressBar = "[" + new string('#', filled) + new string('-', empty) + $"] {i + 1}/{total}";
                    Console.Write($"\r{progressBar}");
                }

                Console.WriteLine("\nEmbedding complete. Saving...");

                string newJson = System.Text.Json.JsonSerializer.Serialize(embeddedProducts, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                });

                await File.WriteAllTextAsync(embeddingsPath, newJson);
                _embeddedProductsByCompany[companyId] = embeddedProducts; // only now assign
                Console.WriteLine("Embeddings saved successfully.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error during embedding for company {company.CompanyName}: {ex.Message}");
        }
        finally
        {
            semaphore.Release();
            _embeddingStatus[companyId] = "Idle";
        }
    }


    public async Task<float[]> GetEmbedding(string text)
        {
            using var client = new HttpClient();
            var requestData = new { model = "nomic-embed-text", prompt = text };
            var content = new StringContent(JsonConvert.SerializeObject(requestData), Encoding.UTF8, "application/json");

            var response = await client.PostAsync(_RootSettings.LocalAiSettings.UrlEmbeddings, content);
            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine("Embedding failed: " + response.StatusCode);
                Console.WriteLine(json);
                return null;
            }

            try
            {
                dynamic result = JsonConvert.DeserializeObject(json);
                return result?.embedding?.ToObject<float[]>();
            }
            catch (Exception ex)
            {
                Console.WriteLine("Embedding parse error: " + ex.Message);
                return null;
            }
        }
    public List<Product> GetTopRelevantProducts(string companyId, string userQuery, List<string> platforms = null)
    {
        if (!_embeddedProductsByCompany.TryGetValue(companyId, out var embeddedProducts) || embeddedProducts == null)
            return new List<Product>();

        var userEmbedding = GetEmbedding(userQuery).Result;
        if (userEmbedding == null) return new List<Product>();

        var filtered = (platforms == null || platforms.Count == 0)
            ? embeddedProducts
            : embeddedProducts.Where(ep => platforms.Any(p =>
                ep.Product.Category.Contains(p, StringComparison.OrdinalIgnoreCase))).ToList();

        return filtered
            .Select(ep => new { ep.Product, Score = CosineSimilarity(ep.Embedding, userEmbedding) })
            .OrderByDescending(x => x.Score)
            .Take(MAXRELEVANTPRODUCTS)
            .Select(x => x.Product)
            .ToList();
    }


    public float CosineSimilarity(float[] vec1, float[] vec2)
    {
        if (vec1 == null || vec2 == null || vec1.Length != vec2.Length) return 0f;

        float dot = 0f, norm1 = 0f, norm2 = 0f;
        for (int i = 0; i < vec1.Length; i++)
        {
            dot += vec1[i] * vec2[i];
            norm1 += vec1[i] * vec1[i];
            norm2 += vec2[i] * vec2[i];
        }
        return dot / (float)(Math.Sqrt(norm1) * Math.Sqrt(norm2));
    }
}
