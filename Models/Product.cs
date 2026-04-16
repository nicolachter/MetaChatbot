using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson;

namespace MetaChatbot.Models
{
    public class Product
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string? Id { get; set; }

        [BsonElement("CompanyId")]
        public string CompanyId { get; set; }
        [BsonElement("Product")]
        public string Name { get; set; }
        [BsonElement("Description")]
        public string Description { get; set; }
        [BsonElement("Category")]
        public string Category { get; set; }
        [BsonElement("Sub-Category")]
        public string SubCategory { get; set; }
        [BsonElement("Price (NIS)")]
        public string Price { get; set; }
        [BsonElement("Link")]
        public string? Link { get; set; }
        [BsonElement("CreatedOn")]
        public DateTime CreatedOn { get; set; }
    }
}
