using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System;

namespace MetaChatbot.Models
{

    public class ProductAnalytics
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; }

        [BsonElement("ProductId")]
        [BsonRepresentation(BsonType.ObjectId)]
        public string ProductId { get; set; }

        [BsonElement("Date")]
        [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
        public DateTime Date { get; set; }  // Store only date (no time)

        [BsonElement("RequestCount")]
        public int RequestCount { get; set; }
    }
}