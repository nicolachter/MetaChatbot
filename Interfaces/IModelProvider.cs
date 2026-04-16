namespace MetaChatbot.Interfaces
{
    public interface IModelProvider
    {
        Task<string> GetResponseAsync(string prompt);
        bool IsRemote { get; }
    }
}
