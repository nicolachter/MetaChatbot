using System.Text.Json.Serialization;

namespace WhatsAppChatbot.Settings
{
    public class GoogleSettings
    {
        public string ClientId { get; set; }

        public string ProjectId { get; set; }

        public string AuthUri { get; set; }

        public string TokenUri { get; set; }

        public string AuthProviderX509CertUrl { get; set; }

        public string ClientSecret { get; set; }

        public List<string> RedirectUris { get; set; }

        public string DetectUrl { get; set; }
    }


}
