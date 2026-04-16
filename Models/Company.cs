using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System.Collections.Concurrent;

namespace MetaChatbot.Models
{
    public class Company
    {
        [BsonId]
        public ObjectId CompanyId { get; set; } // MongoDB uses ObjectId by default for _id

        public string Email { get; set; }
        public string Password { get; set; }
        public string CompanyName { get; set; }
        public string PhoneNumber { get; set; }
        public List<ServiceHoursEntry> CustomerServiceHours { get; set; } = new();
        public string WebId { get; set; }
        public string WhatsAppAccountID { get; set; } // from Meta webhook

        public string FacebookPageId { get; set; } // Messenger page_id

        public string InstagramAccountId { get; set; } // Instagram Business App ID
        public string WhatsapappAccessToken { get; set; }
        public string MessangerAccessToken { get; set; }
        public string InstagramAccessToken { get; set; }
        public string WhatsappPhoneNumberId { get; set; }
        public string AIApiKey { get; set; }
        public string AIApiUrl { get; set; }
        public string AIModel { get; set; }
        public string GoogleApiKey { get; set; }
        public string GoogleApiUrl { get; set; }
        public string GoogleCalendarCredentials { get; set; }

        public string ProductsFilepath { get; set; }
        public string MaxResponseTokens { get; set; }
        public List<string> ExcludedUrls { get; set; }
        public string PfxCertificateFilePath { get; set; }
        public string PfxCertificatePassword { get; set; }
        public string Domain { get; set; }
        public string UserIntentSystemPrompt { get; set; }
        public string SalesSystemPromptTemplate { get; set; }
        public string StartConversationSystemPromptTemplate { get; set; }
        public string TurnAIOnCommand { get; set; }
        public string CustomerServiceRequestResponce { get; set; }
        public string HumanRequestResponce { get; set; }

        public List<string> BotNamesList { get; set; }
        public bool IsActive { get; set; }
        public bool SaveUserDetailsToChatSession { get; set; }
        public int TotalUserMessages { get; set; }
        public int UserMessagesBought { get; set; }
        public string GoogleCalendarId { get; set; }
        public string? GoogleCalendarAccessToken { get; set; }
        public string? GoogleCalendarRefreshToken { get; set; }
        public DateTime? GoogleCalendarTokenExpiry { get; set; }

        public DateTime CreatedOn { get; set; } = DateTime.UtcNow;
        public DateTime LastUpdate { get; set; }

        public enum EmbeddingStatus { Idle, InProgress, Failed, Completed }
        [BsonIgnore]
        private static readonly ConcurrentDictionary<string, EmbeddingStatus> _embeddingStatus = new();
    }

    public class ServiceHoursEntry
    {
        public DayOfWeek Day { get; set; } // Uses built-in enum: Sunday–Saturday
        public List<TimeRange> TimeRanges { get; set; } = new();
    }

    public class TimeRange
    {
        [BsonRepresentation(BsonType.String)]
        public TimeSpan Start { get; set; }

        [BsonRepresentation(BsonType.String)]
        public TimeSpan End { get; set; }
    }



}
