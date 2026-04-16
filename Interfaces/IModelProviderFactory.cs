namespace MetaChatbot.Interfaces
{
    public interface IModelProviderFactory
    {
        IModelProvider Create(string apiKey, string apiUrl, string model);
    }
}
