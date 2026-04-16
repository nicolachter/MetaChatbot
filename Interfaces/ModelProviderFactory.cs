using MetaChatbot.Services;
using WhatsAppChatbot.Settings;

namespace MetaChatbot.Interfaces
{
    public class ModelProviderFactory : IModelProviderFactory
    {
        private readonly RootSettings _settings;
        private readonly IHttpClientFactory _httpClientFactory;

        public ModelProviderFactory(RootSettings settings, IHttpClientFactory httpClientFactory)
        {
            _settings = settings;
            _httpClientFactory = httpClientFactory;
        }

        public IModelProvider Create(string apiKey = null, string model = null, string apiUrl = null)
        {
            var httpClient = _httpClientFactory.CreateClient();

            if (_settings.AiComputeLocation?.ToLower() == "local")
            {
                Console.WriteLine("Using local AI (Ollama)");
                return new OllamaModelProvider(httpClient, _settings.LocalAiSettings.Model, _settings.LocalAiSettings.Url);
            }

            if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(apiUrl) || string.IsNullOrEmpty(model))
            {
                throw new InvalidOperationException("Missing required remote AI parameters.");
            }

            Console.WriteLine("Using remote AI (Mistral or other)");
            return new AIModelProvider(httpClient, apiKey, model, apiUrl);
        }
    }
}
