using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MetaChatbot.Models
{
    public class ChatMessage
    {
        //role is "User" or "Salesperson" (or "system" for first message)
        public string role;
        public string Message { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

    public class AppointmentDetails
    {
        public DateOnly? Date { get; set; }
        public TimeOnly? Time { get; set; }

        public bool HasDate { get; set; } = false;
        public bool HasTime { get; set; } = false;
    }


    public class ChatSession
    {
        [BsonId]
        public string Id { get; set; }

        [BsonElement("CompanyId")]
        public string CompanyId { get; set; } // MongoDB uses ObjectId by default for _id
        public string UserFullName { get; set; }
        public string UserEmail { get; set; }
        public string UserPhoneNumber { get; set; }

        public DateTime CreatedOn { get; set; } = DateTime.UtcNow;

        public DateTime LastUpdate { get; set; } = DateTime.UtcNow;

        public List<ChatMessage> History { get; set; } = new();

        public List<ChatMessage> HistoryWithoutTranslation { get; set; } = new();
        public List<Product> LastRelevantProducts { get; set; } = new();
        public bool IsAiActive { get; set; } = true;

        public bool IsOnboarding { get; set; } = true;
        [BsonIgnore]
        public AppointmentDetails AppointmentDetails { get; set; } = new();
        [BsonIgnore]
        public IntentResult Intent { get; set; }
        [BsonIgnore]
        public string LastSelectedName { get; set; } = "Nicolas";
    }
}
