namespace MetaChatbot.Services
{
    using System.Net.Http.Headers;
    using System.Text.Json;
    using System.Text;
    using MetaChatbot.Interfaces;

    public class AIModelProvider : IModelProvider
    {
        private readonly HttpClient _httpClient;
        private readonly string _apiKey;
        private readonly string _model;
        private readonly string _apiUrl;
        public bool IsRemote => true;

        public AIModelProvider(HttpClient httpClient, string apiKey, string model, string apiUrl)
        {
            _httpClient = httpClient;
            _apiKey = apiKey;
            _model = model;
            _apiUrl = apiUrl;
            Console.WriteLine("Mistral initialized");
        }

        public async Task<string> GetResponseAsync(string prompt)
        {
            var requestBody = new
            {
                model = _model,
                messages = new[] { new { role = "user", content = prompt } }
            };

            // Modify the RetryWithExponentialBackoff method to accept a Func
            // that creates a new request for each retry.
            Func<Task<HttpResponseMessage>> operation = async () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, _apiUrl)
                {
                    Content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json")
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

                return await _httpClient.SendAsync(request);
            };

            // Use retry logic
            HttpResponseMessage response = await RateLimitedRequester.RetryWithFixedDelay(operation);

            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);

            return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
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
