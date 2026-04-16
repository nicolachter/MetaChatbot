using System.Text.Json;
using System.Text.RegularExpressions;
using MetaChatbot.Interfaces;
using Newtonsoft.Json;

namespace MetaChatbot.Services
{
    public class OllamaModelProvider : IModelProvider
    {
        private readonly HttpClient _httpClient;
        private readonly string _model;
        private readonly string _Url;
        public bool IsRemote => false;

        public OllamaModelProvider(HttpClient httpClient, string model, string url)
        {
            _httpClient = httpClient;
            _model = model;
            _Url = url;
        }

        public async Task<string> GetResponseAsync(string prompt)
        {
            var requestBody = new
            {
                model = _model,
                stream = false,
                messages = new[] {
            new { role = "user", content = prompt }
        }
            };

            HttpResponseMessage response = await RetryWithExponentialBackoff(() =>
            {
                var content = JsonContent.Create(requestBody);
                return _httpClient.PostAsync(_Url, content);
            });

            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("message").GetProperty("content").GetString();
        }


        public static async Task<HttpResponseMessage> RetryWithExponentialBackoff(Func<Task<HttpResponseMessage>> operation, int maxRetries = 10, int initialDelayMs = 30)
        {
            int retryCount = 0;
            int delay = initialDelayMs;

            while (retryCount < maxRetries)
            {
                HttpResponseMessage response = await operation();

                if (response.IsSuccessStatusCode)
                    return response;

                // Retry on transient errors
                if ((int)response.StatusCode == 429 || // Too many requests
                    (int)response.StatusCode >= 500)   // Server errors
                {
                    Console.WriteLine($"Transient error: {response.StatusCode}. Retrying in {delay} ms...");
                    await Task.Delay(delay);
                    delay *= 2; // exponential backoff
                    retryCount++;
                }
                else
                {
                    // For non-transient errors, return immediately
                    return response;
                }
            }
            throw new Exception("Max retries exceeded.");
        }
    }

}
