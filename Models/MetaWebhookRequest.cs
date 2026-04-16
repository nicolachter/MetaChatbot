namespace MetaChatbot.Models
{
    public class MetaWebhookRequest
    {
        public List<Entry> entry { get; set; }
        public class Entry
        {
            public List<Change> changes { get; set; }
        }
        public class Change
        {
            public Value value { get; set; }
        }
        public class Value
        {
            public List<Message> messages { get; set; }
            public Metadata metadata { get; set; }
        }
        public class Metadata
        {
            public string phone_number_id { get; set; }
        }
        public class Message
        {
            public string from { get; set; } // WhatsApp ID
            public Text text { get; set; }
            public string id { get; set; }
            public string type { get; set; }
        }
        public class Text
        {
            public string body { get; set; }
        }
    }
}
