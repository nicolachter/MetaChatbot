using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson;
using MongoDB.Driver;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using static WhatsAppChatbot.Controllers.MetaController;
using WhatsAppChatbot.Settings;
using MetaChatbot.Models;
using System.ComponentModel.Design;
using static System.Runtime.InteropServices.JavaScript.JSType;
using System.Text.RegularExpressions;

namespace MetaChatbot.Services
{
    public class MongoDbService
    {
        public readonly IMongoCollection<ChatSession> _chatSessions;
        private readonly IMongoCollection<Product> _productsCollection;
        private readonly IMongoCollection<Company> _companiesCollection;
        private readonly IMongoCollection<ProductAnalytics> _productAnalyticsCollection;

        public MongoDbService(RootSettings rootSettings)
        {
            var client = new MongoClient(rootSettings.MongoDB.URI);
            var db = client.GetDatabase("ChatbotDB");

            _chatSessions = db.GetCollection<ChatSession>("ChatHistories");
            _productsCollection = db.GetCollection<Product>("Products");
            _companiesCollection = db.GetCollection<Company>("Companies");
            _productAnalyticsCollection = db.GetCollection<ProductAnalytics>("ProductAnalytics");

            CreateUniqueIndexes(); 

            Console.WriteLine("MongoDbService Initialized");
        }

        private void CreateUniqueIndexes()
        {
            // Create a unique index on Email field of Company collection
            var emailIndexModel = new CreateIndexModel<Company>(
                Builders<Company>.IndexKeys.Ascending(c => c.Email),
                new CreateIndexOptions { Unique = true }
            );

            _companiesCollection.Indexes.CreateOne(emailIndexModel);
        }

        //method to update daily requests to a product
        public async Task IncrementProductRequestCountAsync(string productId)
        {
            var today = DateTime.UtcNow.Date;

            var filter = Builders<ProductAnalytics>.Filter.And(
                Builders<ProductAnalytics>.Filter.Eq(pa => pa.ProductId, productId),
                Builders<ProductAnalytics>.Filter.Eq(pa => pa.Date, today)
            );

            var update = Builders<ProductAnalytics>.Update.Inc(pa => pa.RequestCount, 1);

            await _productAnalyticsCollection.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true });
        }

        // Method to load all products from MongoDB
        public async Task<List<Product>> LoadProductsAsync()
        {
            return await _productsCollection.Find(Builders<Product>.Filter.Empty).ToListAsync();
        }

        // Save a new chat session to the database
        public async Task UpsertSessionAsync(ChatSession session, List<ChatMessage> newHistory, List<ChatMessage> newUntranslated)
        {
            var filter = Builders<ChatSession>.Filter.Eq(s => s.Id, session.Id);

            var updates = new List<UpdateDefinition<ChatSession>>
    {
        Builders<ChatSession>.Update.SetOnInsert(s => s.Id, session.Id),
        Builders<ChatSession>.Update.SetOnInsert(s => s.CreatedOn, session.CreatedOn),
        Builders<ChatSession>.Update.SetOnInsert(s => s.CompanyId, session.CompanyId),
        Builders<ChatSession>.Update.Set(s => s.LastUpdate, DateTime.UtcNow),
        Builders<ChatSession>.Update.Set(s => s.LastRelevantProducts, session.LastRelevantProducts),
        Builders<ChatSession>.Update.Set(s => s.IsAiActive, session.IsAiActive)

    };

            if (newHistory?.Any() == true)
            {
                updates.Add(Builders<ChatSession>.Update.PushEach(s => s.History, newHistory));
            }

            if (newUntranslated?.Any() == true)
            {
                updates.Add(Builders<ChatSession>.Update.PushEach(s => s.HistoryWithoutTranslation, newUntranslated));
            }

            // Handle user details (with trimming and flags)
            if (!string.IsNullOrWhiteSpace(session.UserFullName))
            {
                session.UserFullName = session.UserFullName.Trim();
                updates.Add(Builders<ChatSession>.Update.Set(s => s.UserFullName, session.UserFullName));
            }

            if (!string.IsNullOrWhiteSpace(session.UserEmail))
            {
                session.UserEmail = session.UserEmail.Trim();
                updates.Add(Builders<ChatSession>.Update.Set(s => s.UserEmail, session.UserEmail));
            }

            if (!string.IsNullOrWhiteSpace(session.UserPhoneNumber))
            {
                session.UserPhoneNumber = session.UserPhoneNumber.Trim();
                updates.Add(Builders<ChatSession>.Update.Set(s => s.UserPhoneNumber, session.UserPhoneNumber));
            }

            var combinedUpdate = Builders<ChatSession>.Update.Combine(updates);
            var options = new UpdateOptions { IsUpsert = true };

            await _chatSessions.UpdateOneAsync(filter, combinedUpdate, options);
        }

        public async Task<bool> CompanyExistsAsync(string companyName)
        {
            var filter = Builders<Company>.Filter.Regex(
                c => c.CompanyName,
                new BsonRegularExpression($"^{Regex.Escape(companyName)}$", "i") // "i" = case-insensitive
            );

            var existingCompany = await _companiesCollection.Find(filter).FirstOrDefaultAsync();
            return existingCompany != null;
        }



        public async Task<Company> GetCompanyByIdAsync(string companyId)
        {

            return await _companiesCollection.Find(c => c.CompanyId == ObjectId.Parse(companyId)).FirstOrDefaultAsync();
        }

        public async Task<Company?> GetCompanyByDomainAsync(string domain)
        {
            var filter = Builders<Company>.Filter.Eq(c => c.Domain, domain);
            return await _companiesCollection.Find(filter).FirstOrDefaultAsync();
        }

        public async Task<List<Company>> GetAllCompaniesAsync()
        {
            return await _companiesCollection.Find(_ => true).ToListAsync();
        }

        public async Task UpdateCompanyAsync(Company company)
        {
            if (company == null || company.CompanyId == ObjectId.Empty)
            {
                throw new ArgumentException("Company or CompanyId is null or empty.");
            }

            var filter = Builders<Company>.Filter.Eq(c => c.CompanyId, company.CompanyId);

            // Automatically update LastUpdate time
            company.LastUpdate = DateTime.UtcNow;

            var update = Builders<Company>.Update
                .Set(c => c.Email, company.Email)
                .Set(c => c.Password, company.Password)
                .Set(c => c.CompanyName, company.CompanyName)
                .Set(c => c.PhoneNumber, company.PhoneNumber)
                .Set(c => c.WhatsAppAccountID, company.WhatsAppAccountID)
                .Set(c => c.FacebookPageId, company.FacebookPageId)
                .Set(c => c.InstagramAccountId, company.InstagramAccountId)
                .Set(c => c.WhatsapappAccessToken, company.WhatsapappAccessToken)
                .Set(c => c.MessangerAccessToken, company.MessangerAccessToken)
                .Set(c => c.InstagramAccessToken, company.InstagramAccessToken)
                .Set(c => c.WhatsappPhoneNumberId, company.WhatsappPhoneNumberId)
                .Set(c => c.AIApiKey, company.AIApiKey)
                .Set(c => c.AIApiUrl, company.AIApiUrl)
                .Set(c => c.AIModel, company.AIModel)
                .Set(c => c.GoogleApiKey, company.GoogleApiKey)
                .Set(c => c.GoogleApiUrl, company.GoogleApiUrl)
                .Set(c => c.ProductsFilepath, company.ProductsFilepath)
                .Set(c => c.MaxResponseTokens, company.MaxResponseTokens)
                .Set(c => c.ExcludedUrls, company.ExcludedUrls)
                .Set(c => c.PfxCertificateFilePath, company.PfxCertificateFilePath)
                .Set(c => c.PfxCertificatePassword, company.PfxCertificatePassword)
                .Set(c => c.Domain, company.Domain)
                .Set(c => c.UserIntentSystemPrompt, company.UserIntentSystemPrompt)
                .Set(c => c.SalesSystemPromptTemplate, company.SalesSystemPromptTemplate)
                .Set(c => c.StartConversationSystemPromptTemplate, company.StartConversationSystemPromptTemplate)
                .Set(c => c.TurnAIOnCommand, company.TurnAIOnCommand)
                .Set(c => c.CustomerServiceRequestResponce, company.CustomerServiceRequestResponce)
                .Set(c => c.HumanRequestResponce, company.HumanRequestResponce)
                .Set(c => c.BotNamesList, company.BotNamesList)
                .Set(c => c.IsActive, company.IsActive)
                .Set(c => c.TotalUserMessages, company.TotalUserMessages)
                .Set(c => c.UserMessagesBought, company.UserMessagesBought)
                .Set(c => c.GoogleCalendarId, company.GoogleCalendarId)
                .Set(c => c.CustomerServiceHours, company.CustomerServiceHours)
                .Set(c => c.LastUpdate, company.LastUpdate)
                .Set(c => c.WebId, company.WebId);

            var options = new UpdateOptions { IsUpsert = false };

            var result = await _companiesCollection.UpdateOneAsync(filter, update, options);

            if (result.MatchedCount == 0)
            {
                throw new Exception("Company not found for update.");
            }
        }

        public async Task<List<Product>> LoadProductsAsync(Company company)
        {
            var filter = Builders<Product>.Filter.Eq("CompanyId", company.CompanyId);  // Use string as field name
            return await _productsCollection.Find(filter).ToListAsync();
        }

        public async Task<Company> GetCompanyFromPlatformaAndPlatformId(string platform, string platformId)
        {
            if (string.IsNullOrEmpty(platform) || string.IsNullOrEmpty(platformId))
            {
                throw new ArgumentException("Platform and PlatformId must be provided");
            }

            platform = platform.ToLower(); // Ensuring case-insensitive comparison

            try
            {
                return await _companiesCollection.Find(x =>
                    (platform == "whatsapp" && x.WhatsAppAccountID == platformId) ||
                    (platform == "messenger" && x.FacebookPageId == platformId) ||
                    (platform == "web" && x.WebId == platformId) ||
                    (platform == "instagram" && x.InstagramAccountId == platformId)
                ).FirstOrDefaultAsync();
            }
            catch (Exception ex)
            {
                // Log the exception or handle it as needed
                Console.WriteLine($"Error resolving company: {ex.Message}");
                return null;
            }
        }

        public async Task InsertCompanyAsync(Company company)
        {
            await _companiesCollection.InsertOneAsync(company);
        }

        public async Task<bool> IsEmailTakenAsync(string email)
        {
            var filter = Builders<Company>.Filter.Eq(c => c.Email, email);
            return await _companiesCollection.Find(filter).AnyAsync();
        }


        // Get the entire session by a user, if needed
        public async Task<ChatSession> GetSessionAsync(string from)
        {
            var filter = Builders<ChatSession>.Filter.Eq(s => s.Id, from);
            return await _chatSessions.Find(filter).FirstOrDefaultAsync();
        }

        public async Task<Company?> GetCompanyByEmailAndPasswordAsync(string email, string hashedPassword)
        {
            var filter = Builders<Company>.Filter.And(
                Builders<Company>.Filter.Eq(c => c.Email, email),
                Builders<Company>.Filter.Eq(c => c.Password, hashedPassword)
            );

            return await _companiesCollection.Find(filter).FirstOrDefaultAsync();
        }

        public async Task SaveGoogleCalendarTokensAsync(string companyId, string accessToken, string refreshToken, DateTime expiry)
        {
            var filter = Builders<Company>.Filter.Eq(c => c.CompanyId, ObjectId.Parse(companyId));

            var update = Builders<Company>.Update
                .Set(c => c.GoogleCalendarAccessToken, accessToken)
                .Set(c => c.GoogleCalendarRefreshToken, refreshToken)
                .Set(c => c.GoogleCalendarTokenExpiry, expiry)
                .Set(c => c.LastUpdate, DateTime.UtcNow);

            await _companiesCollection.UpdateOneAsync(filter, update);
        }

        public async Task<List<string>> GetPlatformsFromQueryAsync(string input, string companyId)
        {
            var filter = Builders<Product>.Filter.Eq(p => p.CompanyId, companyId);

            var categories = await _productsCollection
                .Distinct<string>("Category", filter)
                .ToListAsync();

            return categories
                .Where(c => input.Contains(c, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public async Task<List<Product>> GetProductsByCompanyIdAsync(string companyId)
        {
            var filter = Builders<Product>.Filter.Eq(p => p.CompanyId, companyId);
            return await _productsCollection.Find(filter).ToListAsync();
        }

        public async Task AddProductAsync(Product product)
        {
            // Ensure CreatedOn is set (if not already)
            if (product.CreatedOn == default)
                product.CreatedOn = DateTime.UtcNow;

            await _productsCollection.InsertOneAsync(product);
        }

        public async Task<Product> FindAsync(string productId)
        {
            var filter = Builders<Product>.Filter.Eq(p => p.Id, productId);
            return await _productsCollection.Find(filter).FirstOrDefaultAsync();
        }

        public async Task UpdateAsync(Product product)
        {
            var filter = Builders<Product>.Filter.Eq(p => p.Id, product.Id);
            await _productsCollection.ReplaceOneAsync(filter, product);
        }

        public async Task DeleteAsync(string id)
        {
            var filter = Builders<Product>.Filter.Eq(p => p.Id, id);
            await _productsCollection.DeleteOneAsync(filter);
        }
    }

    public class ProductWrapper
    {
        [BsonId]
        public ObjectId Id { get; set; }

        public Product Product { get; set; }
    }
}
