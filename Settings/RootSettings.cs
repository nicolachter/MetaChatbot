namespace WhatsAppChatbot.Settings
{
    public class RootSettings
    {
        public GoogleSettings Google { get; set; }
        public MongoDBSettings MongoDB { get; set; }
        public AppSettings App { get; set; }
        public LocalAiSettings LocalAiSettings { get; set; }
        public string RunInConsole { get; set; }
        public string AiComputeLocation { get; set; }
        public MetaSettings Meta { get; set; }

        public string BaseUrl = "https://lachtersoftwares.duckdns.com/";

    }
}
