using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System;

namespace MetaChatbot.Models
{
    public class User
    {
        // MongoDB automatically creates an _id field as ObjectId
        [BsonId]
        public ObjectId Id { get; set; }

        [BsonElement("Email")]
        public string Email { get; set; }

        [BsonElement("Username")]
        public string Username { get; set; }

        [BsonElement("Password")]
        public string Password { get; set; }

        [BsonElement("CompanyName")]
        public string CompanyName { get; set; }

        [BsonElement("Role")]
        public string Role { get; set; }

        [BsonElement("CreatedAt")]
        public DateTime CreatedAt { get; set; }

        // Default constructor for MongoDB deserialization
        public User() { }

        // Constructor for easy initialization
        public User(string email, string password, string companyName, string role, DateTime createdAt)
        {
            Email = email;
            Password = password;
            CompanyName = companyName;
            Role = role;
            CreatedAt = createdAt;
        }
    }
}