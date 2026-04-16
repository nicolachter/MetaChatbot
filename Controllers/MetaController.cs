using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using MongoDB.Driver;
using WhatsAppChatbot.Settings;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson;
using System.Text.Json;
using System.Net.Http.Headers;
using MetaChatbot.Services;
using MetaChatbot.Models;
using MetaChatbot.Interfaces;
using Tesseract;
using Vosk;
using System.IO;
using System.Threading.Tasks;
using Twilio.TwiML.Messaging;
using static MetaChatbot.Models.MetaWebhookRequest;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Google.Apis.Calendar.v3;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2;
using System.Runtime.InteropServices;
using System;
using TimeZoneConverter;
using MetaChatbot.Models;


namespace WhatsAppChatbot.Controllers
{
    [Route("/api")]
    [ApiController]
    public class MetaController : ControllerBase
    {
        private readonly RootSettings _RootSettings;
        private readonly MongoDbService _mongoDbService;
        private readonly IModelProviderFactory _modelProviderFactory;

        // Handle shutdown logic
        private readonly IHostApplicationLifetime _applicationLifetime;
        private readonly IHost _host;
        private readonly bool _isConsoleMode;
        private GoogleCalendarService _GoogleCalendarService;

        public static List<Product> productList;  // List to hold product details
        static public int MaxResponseTokens = 200;
        private readonly ProductEmbeddingService _embeddingService;
        private readonly HttpClient _httpClient;

        // Dictionary to store chat history by phone number
        private static ConcurrentDictionary<string, ChatSession> chatSessions = new();

        public enum AppointmentIntent
        {
            Unknown,
            AskingForAvailability,
            ProvidedDateOnly,
            ProvidedTimeOnly,
            ProvidedDateAndTime,
            UpdateAppointment,
            NotInteresed
        }

        public class AppointmentClassificationResult
        {
            public AppointmentIntent Intent { get; set; }
            public string? ExtractedValue { get; set; } // Could be a date, time, or full string
        }

        public class AvailabilityResult
        {
            public bool IsAvailable { get; set; }
            public List<TimeRange> AvailableRanges { get; set; } = new();
        }

        public MetaController(GoogleCalendarService googleCalendarService, RootSettings settings, IModelProviderFactory modelProviderFactory, IHostApplicationLifetime applicationLifetime, IHost host, MongoDbService mongoDbService, ProductEmbeddingService embeddingService, IHttpClientFactory httpClientFactory)
        {
            _RootSettings = settings;
            _embeddingService = embeddingService;
            _modelProviderFactory = modelProviderFactory;
            _httpClient = httpClientFactory.CreateClient();

            if (!int.TryParse(_RootSettings.App.MaxResponseTokens, out MaxResponseTokens))
            {
                Console.WriteLine("Invalid MaxResponseTokens in appsettings, MaxResponseTokens set to default (200)");
            }

            _isConsoleMode = _RootSettings.RunInConsole.ToLower() == "true";

            _mongoDbService = mongoDbService;
            _GoogleCalendarService = googleCalendarService;
            _applicationLifetime = applicationLifetime;
            _host = host;
            _applicationLifetime.ApplicationStopping.Register(OnShutdown);
        }

         public async Task InitializeAsync()
        {
            productList = await _mongoDbService.LoadProductsAsync();
        }

        private string NumberToWords(long number)
        {
            if (number == 0)
                return "zero";

            if (number < 0)
                return "minus " + NumberToWords(Math.Abs(number));

            string words = "";

            if ((number / 1_000_000_000) > 0)
            {
                words += NumberToWords(number / 1_000_000_000) + " billion ";
                number %= 1_000_000_000;
            }

            if ((number / 1_000_000) > 0)
            {
                words += NumberToWords(number / 1_000_000) + " million ";
                number %= 1_000_000;
            }

            if ((number / 1000) > 0)
            {
                words += NumberToWords(number / 1000) + " thousand ";
                number %= 1000;
            }

            if ((number / 100) > 0)
            {
                words += NumberToWords(number / 100) + " hundred ";
                number %= 100;
            }

            if (number > 0)
            {
                if (words != "") words += "and ";

                var unitsMap = new[] {
                "zero", "one", "two", "three", "four", "five", "six",
                "seven", "eight", "nine", "ten", "eleven", "twelve",
                "thirteen", "fourteen", "fifteen", "sixteen",
                "seventeen", "eighteen", "nineteen"
                };
                var tensMap = new[] {
                "zero", "ten", "twenty", "thirty", "forty", "fifty",
                "sixty", "seventy", "eighty", "ninety"
                };

                if (number < 20)
                    words += unitsMap[number];
                else
                {
                    words += tensMap[number / 10];
                    if ((number % 10) > 0)
                        words += "-" + unitsMap[number % 10];
                }
            }

            return words.Trim();
        }

        private string NormalizeInput(string input)
        {
            input = input.Trim();

            if (long.TryParse(input, out long number))
            {
                return NumberToWords(number);
            }

            return input;
        }

        private void RemoveAiArtifacts(ref string input)
        {
            // Ensure AI doesn't fabricate chat continuation, will make response up to next "user: ..."
            input = Regex.Replace(input, @"user:.*", "", RegexOptions.IgnoreCase).Trim();

        // Ensure AI doesn't fabricate chat continuation, will make response up to next "user: ..."
        input = Regex.Replace(input, @"salesperson:.*", "", RegexOptions.IgnoreCase).Trim();

        // Ensure AI doesn't fabricate chat continuation, will make response up to next "**Edit:** ..."
        input = Regex.Replace(input, @"\*\*Edit:\*\*.*", "", RegexOptions.IgnoreCase).Trim();

            // Removes "*note:" and everything after it (case-insensitive)
            input = Regex.Replace(input, @"\*note:.*", "", RegexOptions.IgnoreCase).Trim();

            // Removes "*note:" and everything after it (case-insensitive)
            input = Regex.Replace(input, @"\(note:.*", "", RegexOptions.IgnoreCase).Trim();

            // Only extract the part after </think> if it exists
            if (input.Contains("</think>", StringComparison.OrdinalIgnoreCase))
            {
                // Use regex to extract the string after </think>
                input = Regex.Match(input, @"</think>\s*(.*)").Groups[1].Value;
            }
        }

        [Route("/webhook")]
        [HttpGet]
        public IActionResult VerifyWebhook([FromQuery(Name = "hub.mode")] string mode,
                                   [FromQuery(Name = "hub.verify_token")] string token,
                                   [FromQuery(Name = "hub.challenge")] string challenge)
        {
            if (mode == "subscribe" && token == _RootSettings.Meta.VerifyPassword)
            {
                Console.WriteLine("Webhook verified successfully.");
                return Content(challenge);
            }

            Console.WriteLine("Webhook verification failed.");
            return Forbid();
        }

        //TODO: update admin id
        private bool IsAdminMessage(string senderId)
        {
            // List of admin IDs (replace with actual IDs of your admins)
            var adminIds = new List<string> { "adminId1", "adminId2" };

            // Check if the sender ID is in the list of admin IDs
            return adminIds.Contains(senderId);
        }

        // Add this to the class scope
        private static ConcurrentDictionary<string, int> messageVersions = new();
        public async Task<string> IsValidNameAsync(string input, Company company)
        {
            if (string.IsNullOrWhiteSpace(input) || input.Trim().Length <= 1)
                return "no";

            return await AskAiIfValidAsync(input, "name", company);
        }

        public async Task<string> IsValidEmailAsync(string input, Company company)
        {
            if (string.IsNullOrWhiteSpace(input))
                return "no";

            return await AskAiIfValidAsync(input, "email", company);
        }

        public async Task<string> IsValidPhoneAsync(string input, Company company)
        {
            if (string.IsNullOrWhiteSpace(input))
                return "no";

            return await AskAiIfValidAsync(input, "phone", company);
        }


        public async Task<string> AskAiIfValidAsync(string input, string type, Company company)
        {
            string prompt = type.ToLower() switch
            {
                "name" => $"Is the following a human name? Respond only with the name if valid, or 'no'.\n\n\"{input}\"",
                "email" => $"Is this a valid email address? Respond only with the email address if valid, or 'no'.\n\n\"{input}\"",
                "phone" => $"Is this a valid phone number? Respond only with the phone number if valid, or 'no'.\n\n\"{input}\"",
                _ => throw new ArgumentException("Unknown validation type", nameof(type))
            };

            var message = new List<ChatMessage>
            {
                new ChatMessage { role = "user", Message = prompt }
            };

            try
            {
                IModelProvider modelProvider = _RootSettings.AiComputeLocation?.ToLower() == "remote"
                    ? _modelProviderFactory.Create(company.AIApiKey, company.AIModel, company.AIApiUrl)
                    : _modelProviderFactory.Create(null, _RootSettings.LocalAiSettings.Model, _RootSettings.LocalAiSettings.Url);

                var requestBody = new
                {
                    model = modelProvider.IsRemote ? company.AIModel : _RootSettings.LocalAiSettings.Model,
                    message,
                    temperature = 0.0
                };

                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("\n--- SENDING TO AI ---");
                Console.WriteLine(JsonConvert.SerializeObject(requestBody, Formatting.Indented));
                Console.WriteLine("--------------------------\n");
                Console.ResetColor();

                string chatPrompt = string.Join("\n", message.Select(m => $"{m.role}: {m.Message}"));
                string result = await modelProvider.GetResponseAsync(chatPrompt);
                string cleaned = result.Trim();

                // Always return the AI's trimmed response (should be 'no' or a valid value)
                return cleaned;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AI provider error: {ex.Message}");
                return "no";
            }
        }


        private async Task<ChatSession> GetOrCreateSimpleSessionAsync(string from, string platform, string platformId)
        {
            // Check if the session already exists in the local cache (chatSessions)
            if (chatSessions.TryGetValue(from, out var existingSession))
            {
                return existingSession;
            }

            // Retrieve the company from MongoDB using platform and platformId
            Company company = await _mongoDbService.GetCompanyFromPlatformaAndPlatformId(platform, platformId);

            // Query MongoDB to check if the session already exists
            var filter = Builders<ChatSession>.Filter.Eq(s => s.Id, from);
            var session = await _mongoDbService._chatSessions.Find(filter).FirstOrDefaultAsync();

            // If the session does not exist in the database, create a new one
            if (session == null)
            {
                session = new ChatSession
                {
                    Id = from,
                    LastSelectedName = NamePicker.ChooseRandomName(company.BotNamesList),
                    CompanyId = company.CompanyId.ToString(),
                    IsAiActive = true,
                };

                // Insert the new session into MongoDB
                await _mongoDbService._chatSessions.InsertOneAsync(session);
            }

            // Add the session to the local cache for quicker access next time
            chatSessions.TryAdd(from, session);

            return session;
        }

        private async Task<ChatSession> GetOrCreateSessionAsync(string from, string platform, string platformId)
        {
            if (chatSessions.TryGetValue(from, out var existingSession))
            {
                return existingSession;
            }

            Company company = await _mongoDbService.GetCompanyFromPlatformaAndPlatformId(platform, platformId);

            var session = new ChatSession
            {
                Id = from,
                LastSelectedName = NamePicker.ChooseRandomName(company.BotNamesList),
                CompanyId = company.CompanyId.ToString(),
                UserEmail = chatSessions[from].UserEmail,
                UserFullName = chatSessions[from].UserFullName,
                UserPhoneNumber = chatSessions[from].UserPhoneNumber,
                IsOnboarding = false
            };

            string systemMessage = company.StartConversationSystemPromptTemplate
                .Replace("{LastSelectedName}", session.LastSelectedName);

            session.History.Add(new ChatMessage
            {
                role = "system",
                Message = systemMessage,
                Timestamp = DateTime.UtcNow
            });

            chatSessions.TryAdd(from, session);

            await _mongoDbService.UpsertSessionAsync(session,null,null);
            return session;
        }


        //method gets session, sees how many last user messages there is, combines them into single message
        //updates history and historywt and returns combinedmessage in english
        private async Task<(string,string)> combinedMessages (ChatSession session,Company company)
        {
            Translator translator = new Translator(_RootSettings.Google.DetectUrl, company);
            // Find the index of the last salesperson/system message
            var HistoryWT = session.HistoryWithoutTranslation;
            int lastNonUserIndex = HistoryWT.FindLastIndex(msg => msg.role.ToLower() != "user");

            // Take only user messages after that point
            var userMessagesToCombine = HistoryWT
                .Skip(lastNonUserIndex + 1)
                .Where(msg => msg.role.ToLower() == "user")
                .OrderBy(msg => msg.Timestamp)
                .ToList();


            // Step 2: Combine the messages
            string combinedUserMessages = string.Join(" ", userMessagesToCombine.Select(m => m.Message));

            // Step 3: Remove those messages from historyWT
            foreach (var msg in userMessagesToCombine)
            {
                session.HistoryWithoutTranslation.Remove(msg);
            }

            combinedUserMessages = NormalizeInput(combinedUserMessages);
            //store the combined message in history (without translation)
            ChatMessage combinedMessagesMsg = new ChatMessage
            {
                role = "user",
                Message = combinedUserMessages,
                Timestamp = DateTime.UtcNow
            };
            session.HistoryWithoutTranslation.Add(combinedMessagesMsg);

            // Translate the user message to English and normalize it
            string detectedLang = await translator.DetectLanguageAsync(combinedUserMessages);
            if (detectedLang == "und") detectedLang = "en";
            string translatedBody = detectedLang != "en" ? await translator.TranslateTextAsync(combinedUserMessages, "en") : combinedUserMessages;

            // Find the index of the last salesperson/system message
            var History = session.History;
            int lastNonUserIndex2 = History.FindLastIndex(msg => msg.role.ToLower() != "user");

            // Take only user messages after that point
            var userMessagesToCombine2 = History
                .Skip(lastNonUserIndex2 + 1)
                .Where(msg => msg.role.ToLower() == "user")
                .OrderBy(msg => msg.Timestamp)
                .ToList();


            // Step 2: Combine the messages in history
            string combinedUserMessages2 = string.Join(" ", userMessagesToCombine2.Select(m => m.Message));

            // Step 3: Remove those messages from history
            foreach (var msg in userMessagesToCombine2)
            {
                session.History.Remove(msg);
            }

            //make translated combined user message message
            ChatMessage combUsrMsgMsgtranslated = new ChatMessage
            {
                role = "user",
                Message = translatedBody,
                Timestamp = DateTime.UtcNow
            };
            session.History.Add(combUsrMsgMsgtranslated);

            return (translatedBody,detectedLang);
        }

        private async Task<string?> HandleUserOnboardingAsync(string from, string body, string platform, string platformId)
        {
            var session = chatSessions[from] = await GetOrCreateSimpleSessionAsync(from, platform, platformId);
            Company company = await _mongoDbService.GetCompanyFromPlatformaAndPlatformId(platform, platformId);

            //if company doesnt want user details
            if (!company.SaveUserDetailsToChatSession)
                return null;

            var translator = new Translator(_RootSettings.Google.DetectUrl, company);
            var detectedLang = await translator.DetectLanguageAsync(body);
            if(detectedLang == "und") detectedLang = "en";
            body = await translator.TranslateTextAsync(body, "en");
            string response;
            string fallbackResponse;

            if (session.UserFullName == null)
            {
                string NameResult = await IsValidNameAsync(body, company);

                if (!NameResult.StartsWith("no", StringComparison.OrdinalIgnoreCase))
                {
                    session.UserFullName = NameResult;
                    response = company.IsActive
                        ? $"Thanks {NameResult}! Could you please share your email address?"
                        : "The subscription has ended.";
                    await _mongoDbService.UpsertSessionAsync(session,null,null);
                }
                else
                {
                    response = company.IsActive
                        ? "Welcome! Please tell me your name to get started."
                        : "The subscription has ended.";
                }
            }
            else if (session.UserEmail == null)
            {
                string EmailResult = await IsValidEmailAsync(body, company);

                if (!EmailResult.StartsWith("no", StringComparison.OrdinalIgnoreCase))
                {
                    session.UserEmail = EmailResult;
                    response = company.IsActive
                        ? $"i saved your email: {EmailResult}, lastly, what's your phone number?"
                        : "The subscription has ended.";
                    await _mongoDbService.UpsertSessionAsync(session,null,null);
                }
                else
                {
                    response = company.IsActive
                        ? "Please provide a valid email address (e.g., you@example.com)."
                        : "The subscription has ended.";
                }
            }
            else if (session.UserPhoneNumber == null)
            {
                string PhoneResult = await IsValidPhoneAsync(body, company);

                if (!PhoneResult.StartsWith("no", StringComparison.OrdinalIgnoreCase))
                {
                    session.UserPhoneNumber = PhoneResult;
                    response = company.IsActive
                        ? $"I saved your phone: {PhoneResult}! You're all set. How can I help you today?"
                        : "The subscription has ended.";
                    await _mongoDbService.UpsertSessionAsync(session,null,null);
                }
                else
                {
                    response = company.IsActive
                        ? "Please enter a valid phone number (digits only)."
                        : "The subscription has ended.";
                }
            }
            else
            {
                return null; // All data already collected
            }

            var translatedResponse = await translator.TranslateTextAsync(response, detectedLang);
            var responseError = await RespondToPlatformAsync(platform, from, translatedResponse, company);
            if (responseError != null)
            {
                return responseError;
            }

            return response;
        }

        public async Task<string> HandleIncomingMessageAsync(string From, string body, string platform,string platformId)
        {
            try
            {
                Console.WriteLine($"Incoming message from {platform} ({From}): {body}");

                string responseError,detectedLang;
                Company company;
                Translator translator;

                var onboardingResult = await HandleUserOnboardingAsync(From, body, platform, platformId);
                if (onboardingResult != null)
                {
                    return onboardingResult;
                }

                // Get or create session
                ChatSession chatSession = await GetOrCreateSessionAsync(From, platform, platformId);

                //check if company is a paying member
                company = await _mongoDbService.GetCompanyByIdAsync(chatSession.CompanyId);
                if(company.IsActive == false)
                {
                    return "not a paying customer.";
                }
                translator = new Translator(_RootSettings.Google.DetectUrl, company);


                //save user message to session history
                ChatMessage userMessage = new ChatMessage { role = "user", Message = body, Timestamp = DateTime.UtcNow };
                ChatMessage userMessageTrns = new ChatMessage { role = "user", Message = await translator.TranslateTextAsync(body, "en"), Timestamp = DateTime.UtcNow };

                chatSession.HistoryWithoutTranslation.Add(userMessage);
                chatSession.History.Add(userMessageTrns);


                // Track version for cancellation
                int version = messageVersions.AddOrUpdate(From, 1, (_, oldVersion) => oldVersion + 1);

                // First check: If the user has sent a new message while AI is still processing
                if (version != messageVersions[From])
                {
                    Console.WriteLine($"Discarded outdated AI response for {From} (version check before processing).");
                    return "Message was skipped due to a newer one being received.";
                }

                (string translatedBody, detectedLang) = await combinedMessages(chatSession,company);

                await Task.Delay(2000);
                // Second check: If the user has sent a new message while AI is still processing
                if (version != messageVersions[From])
                {
                    Console.WriteLine($"Discarded outdated AI response for {From} (version check before processing).");
                    return "Message was skipped due to a newer one being received.";
                }

                // Process AI response
                string botReplyinLang = await GetChatbotResponse(From, translatedBody, detectedLang,company);

                // Third check: After AI finishes processing, check if a newer message has been received
                if (version != messageVersions[From])
                {
                    //remove bot reply from history
                    chatSession.History.RemoveAt(chatSession.History.Count - 1);
                    Console.WriteLine($"Discarded outdated AI response for {From} (version check after processing).");
                    return "Message was skipped due to a newer one being received.";
                }


                // Save both the user message and combined bot response to the session
                var botMessage = new ChatMessage { role = "salesperson", Message = botReplyinLang, Timestamp = DateTime.UtcNow };
                chatSession.HistoryWithoutTranslation.Add(botMessage);
                chatSession.LastUpdate = DateTime.UtcNow;
                company.TotalUserMessages++;
                await _mongoDbService.UpsertSessionAsync(chatSession, new List<ChatMessage> { chatSession.History[^2], chatSession.History.Last() }, new List<ChatMessage> { chatSession.HistoryWithoutTranslation[^2], botMessage });
                await _mongoDbService.UpdateCompanyAsync(company);

                // Send the combined message to the platform (WhatsApp, Messenger, etc.)
                responseError = await RespondToPlatformAsync(platform, From, botReplyinLang, company);
                if (responseError != null)
                {
                    return responseError;
                }

                return botReplyinLang;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling message from {platform} ({From}): {ex.Message}");
                return "Sorry, we couldn't process the message at this time.";
            }
        }

        private async Task<string?> RespondToPlatformAsync(string platform, string from, string message, Company company)
        {
            if (_isConsoleMode)
            {
                Console.WriteLine($"\nCombined response to {from} ({platform}):\n{message}\n");

                return null; // No need to respond in console mode
            }

            switch (platform)
            {
                case "WhatsApp":
                    await RespondToWhatsAppAsync(from, message, company);
                    break;
                case "Messenger":
                    await RespondToMessengerOrInstagramAsync(from, message, platform, company);
                    return null;
                case "Web":
                    return null;
                case "Instagram":
                    await RespondToMessengerOrInstagramAsync(from, message, platform, company);
                    break;
                default:
                    return "Unknown platform or missing configuration.";
            }

            return null;
        }

        [HttpPost("/webhook")]
        public IActionResult ReceiveMetaWebhook([FromBody] JsonElement body)
        {
            try
            {
                _ = Task.Run(() => ProcessWebhookAsync(body));
                return Ok();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Webhook handling error: {ex}");
                return StatusCode(500, "Internal Server Error");
            }
        }

        private async Task ProcessWebhookAsync(JsonElement body)
        {
            try
            {
                if (!body.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    return;

                foreach (var entry in entries.EnumerateArray())
                {
                    string platformId = entry.GetProperty("id").GetString();

                    // Handle WhatsApp and Instagram from "changes" array
                    if (entry.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var change in changes.EnumerateArray())
                        {
                            var field = change.GetProperty("field").GetString();

                            if (field == "messages" && change.TryGetProperty("value", out var value))
                            {
                                // WhatsApp messages
                                if (value.TryGetProperty("messages", out var messagesArray) && messagesArray.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var message in messagesArray.EnumerateArray())
                                    {
                                        var from = message.GetProperty("from").GetString();
                                        var bodyText = message.GetProperty("text").GetProperty("body").GetString();

                                        if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(bodyText))
                                        {
                                            await HandleIncomingMessageAsync(from, bodyText, "WhatsApp", platformId);
                                        }
                                    }
                                }
                                // Instagram messages
                                else if (value.TryGetProperty("sender", out var sender) &&
                                         value.TryGetProperty("message", out var messageObj) &&
                                         messageObj.TryGetProperty("text", out var textObj))
                                {
                                    var senderId = sender.GetProperty("id").GetString();
                                    var messageText = textObj.GetString();

                                    if (!string.IsNullOrEmpty(senderId) && !string.IsNullOrEmpty(messageText))
                                    {
                                        await HandleIncomingMessageAsync(senderId, messageText, "Instagram", platformId);
                                    }
                                }
                            }
                        }
                    }

                    // Handle Messenger messages from "messaging" array
                    if (!entry.TryGetProperty("messaging", out var messagingEvents) || messagingEvents.ValueKind != JsonValueKind.Array)
                        continue;

                    string platform = platformId?.Contains("instagram") == true ? "Instagram" : "Messenger";

                    var company = await _mongoDbService.GetCompanyFromPlatformaAndPlatformId(platform, platformId);
                    if (company == null)
                    {
                        Console.WriteLine($"Company not found for platform: {platform}, platformId: {platformId}");
                        continue;
                    }

                    foreach (var evt in messagingEvents.EnumerateArray())
                    {
                        if (!evt.TryGetProperty("sender", out var sender) ||
                            !sender.TryGetProperty("id", out var senderIdProp) ||
                            senderIdProp.ValueKind != JsonValueKind.String)
                            continue;

                        string senderId = senderIdProp.GetString();

                        if (!evt.TryGetProperty("message", out var message))
                            continue;

                        if (!message.TryGetProperty("text", out var messageTextProp) || messageTextProp.ValueKind != JsonValueKind.String)
                            continue;

                        string messageText = messageTextProp.GetString();

                        if (IsEchoMessage(evt, company, platform, platformId, senderId))
                        {
                            await HandleEchoMessageAsync(evt, messageText, company, platform, platformId);
                            continue;
                        }

                        if (string.IsNullOrEmpty(senderId) || string.IsNullOrEmpty(messageText))
                            continue;

                        var chatSession = await GetOrCreateSimpleSessionAsync(senderId, platform, platformId);

                        if (chatSession.IsAiActive)
                        {
                            await HandleIncomingMessageAsync(senderId, messageText, platform, platformId);
                        }
                        else
                        {
                            await SaveUserMessageAsync(chatSession, messageText, company);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error processing webhook: {ex.Message}");
            }
        }

        //TODO: fix for instagram
        bool IsEchoMessage(JsonElement evt, Company company, string platform, string platformId, string senderId)
        {
            if (!evt.TryGetProperty("message", out var message) ||
                !message.TryGetProperty("is_echo", out var isEcho) ||
                !isEcho.GetBoolean())
                return false;
            if(platform == "Messenger")
                return platformId == company.FacebookPageId && senderId == company.FacebookPageId;
            else if (platform == "Instagram")
                return platformId == company.InstagramAccountId && senderId == company.InstagramAccountId; //probably not right
            else 
                return platformId == company.WhatsAppAccountID && platform == "Whatsapp" && senderId == company.WhatsappPhoneNumberId;

        }

        async Task HandleEchoMessageAsync(JsonElement evt, string messageText, Company company, string platform, string platformId)
        {
            string recipientId = evt.GetProperty("recipient").GetProperty("id").GetString();
            var chatSession = await GetOrCreateSimpleSessionAsync(recipientId, platform, platformId);

            //if its is onboarding messages then return
            if (chatSession.IsOnboarding && company.SaveUserDetailsToChatSession)
                return;

            var lastSalespersonMessage = chatSession.HistoryWithoutTranslation.LastOrDefault(m => m.role == "salesperson");
            if (lastSalespersonMessage != null && messageText == lastSalespersonMessage.Message)
                return;

            //if we got here its a human salesperson message
            chatSession.IsAiActive = false;

            var translator = new Translator(_RootSettings.Google.DetectUrl, company);

            var salesPersonMessage = new ChatMessage { role = "human_salesperson", Message = messageText, Timestamp = DateTime.UtcNow };
            var salesPersonMessageTrns = new ChatMessage { role = "human_salesperson", Message = await translator.TranslateTextAsync(messageText, "en"), Timestamp = DateTime.UtcNow };

            chatSession.HistoryWithoutTranslation.Add(salesPersonMessage);
            chatSession.History.Add(salesPersonMessageTrns);

            // Check if AI should be enabled
            var embeddedUserMessage = await _embeddingService.GetEmbedding(salesPersonMessageTrns.Message);
            var embeddedCommand = await _embeddingService.GetEmbedding(company.TurnAIOnCommand);
            double similarity = _embeddingService.CosineSimilarity(embeddedUserMessage, embeddedCommand);

            if(similarity > 0.9)
                chatSession.IsAiActive = true;

            Console.WriteLine($"AI is {(chatSession.IsAiActive ? "on" : "off")} for messenger: {recipientId}");

            await _mongoDbService.UpsertSessionAsync(chatSession,
                new List<ChatMessage> { salesPersonMessageTrns },
                new List<ChatMessage> { salesPersonMessage });
        }

        async Task SaveUserMessageAsync(ChatSession chatSession, string messageText, Company company)
        {
            var translator = new Translator(_RootSettings.Google.DetectUrl, company);

            var userMessage = new ChatMessage { role = "user", Message = messageText, Timestamp = DateTime.UtcNow };
            var userMessageTrns = new ChatMessage { role = "user", Message = await translator.TranslateTextAsync(messageText, "en"), Timestamp = DateTime.UtcNow };

            chatSession.HistoryWithoutTranslation.Add(userMessage);
            chatSession.History.Add(userMessageTrns);

            await _mongoDbService.UpsertSessionAsync(chatSession,
                new List<ChatMessage> { userMessageTrns },
                new List<ChatMessage> { userMessage });
        }

        private async Task RespondToMessengerOrInstagramAsync(string recipientId, string message, string platform,Company company)
        {
            string accessToken = platform.ToLower() switch
            {
                "messenger" => company.MessangerAccessToken,
                "instagram" => company.InstagramAccessToken,
                _ => throw new ArgumentException("Invalid platform. Must be 'messenger' or 'instagram'.")
            };

            var url = $"https://graph.facebook.com/v18.0/me/messages?access_token={accessToken}";

            var payload = new
            {
                messaging_type = "RESPONSE",
                recipient = new { id = recipientId },
                message = new { text = message }
            };

            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json")
            };

            try
            {
                var response = await RetryWithExponentialBackoff(() => _httpClient.SendAsync(request));

                var result = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[{platform}] API error: {response.StatusCode} - {result}");
                }
                else
                {
                    Console.WriteLine($"[{platform}] Message sent successfully to {recipientId}: {result}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{platform}] Failed to send message after retries: {ex.Message}");
            }
        }

        private async Task RespondToWhatsAppAsync(string to, string message,Company company)
        {
            var url = $"https://graph.facebook.com/v18.0/{company.WhatsappPhoneNumberId}/messages";

            Func<Task<HttpResponseMessage>> operation = () =>
            {
                var payload = new
                {
                    messaging_product = "whatsapp",
                    to = to,
                    type = "text",
                    text = new { body = message }
                };

                var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json")
                };

                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", company.WhatsapappAccessToken);
                return _httpClient.SendAsync(request);
            };

            try
            {
                var response = await RetryWithExponentialBackoff(operation);
                var result = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"Meta API error: {response.StatusCode} - {result}");
                }
                else
                {
                    Console.WriteLine($"WhatsApp message sent successfully to {to}: {result}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error sending WhatsApp message to {to} after retries: {ex.Message}");
            }
        }


        [HttpGet("/instagram-auth")]
        public IActionResult InstagramAuthRedirect([FromQuery] string code)
        {
            // You can log the code or just display a message.
            return Content("Instagram authorization successful. You can close this tab.");
        }

        private async Task<string> GetChatbotResponse(string From, string userMessage, string selectedLang,Company company)
        {
            // Step 1: Get the initial response from the chatbot (Mistral)
            string response = await SendToMistral(chatSessions[From].History, From, company);
            UrlProtector urlProtect = new UrlProtector(company);
            //remove ai artifacts
            RemoveAiArtifacts(ref response);

            // Log outgoing message (optional)
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"\nAI response before URL fix to {From}:\n{response}\n");
            Console.ResetColor();

            // Step 2: Protect the URLs in the response
            var (protectedText, urls) = urlProtect.ProtectUrls(response);

            //fix URL's and save them to chathistory
            var FixedUrlText = urlProtect.RestoreUrls(protectedText, urls);

            //save fixed bot message to session
            chatSessions[From].History.Add(new ChatMessage
            {
                role = "salesperson",
                Message = FixedUrlText,
                Timestamp = DateTime.UtcNow
            });

            // Step 3: Translate the text (excluding URLs) to user's language
            Translator translator = new Translator(_RootSettings.Google.DetectUrl, company);
            string translatedText = await translator.TranslateTextAsync(protectedText, selectedLang);

            // Step 4: Restore the URLs in the translated text
            translatedText = urlProtect.RestoreUrls(translatedText, urls);

            // Return the final translated message
            return translatedText;
        }

        private async Task<IntentResult> DetectUserIntentAsync(string userMessage, Company company)
        {
            var messages = new List<Dictionary<string, string>>
            {
                new()
                {
                    ["role"] = "system",
                    ["content"] = company.UserIntentSystemPrompt
                },
                new() { ["role"] = "user", ["content"] = userMessage }
            };

            string model = _RootSettings.LocalAiSettings.Model;  // Default to local AI model
            string apiKey = company.AIApiKey;
            string apiUrl = company.AIApiUrl;

            // Check if AI mode is remote or local
            bool isRemote = _RootSettings.AiComputeLocation?.ToLower() == "remote";

            if (isRemote)
            {
                model = company.AIModel;  // Use company's model for remote mode
                                          // Here you would likely need to use the apiKey and apiUrl in your remote request
            }

            var requestBody = new
            {
                model = model,
                messages,
                temperature = 0.0
            };

            // Initialize the model provider based on the company settings
            IModelProvider modelProvider;

            try
            {
                // Build prompt for request
                string prompt = string.Join("\n", messages.Select(m => $"{m["role"]}: {m["content"]}"));

                string response = string.Empty;  // Initialize response variable

                // Check if AI is remote or local
                if (_RootSettings.AiComputeLocation?.ToLower() == "remote")
                {
                    // Remote AI: create the model provider with the company's API details
                    modelProvider = _modelProviderFactory.Create(company.AIApiKey, company.AIModel, company.AIApiUrl);
                    response = await modelProvider.GetResponseAsync(prompt); // Assign the response here
                }
                else
                {
                    // Local AI: use the local AI model from settings
                    modelProvider = _modelProviderFactory.Create(null, _RootSettings.LocalAiSettings.Model, _RootSettings.LocalAiSettings.Url);
                    response = await modelProvider.GetResponseAsync(prompt); // Assign the response here
                }

                // Clean up the response (strip markdown, etc.)
                response = response.Trim();
                if (response.StartsWith("```json"))
                    response = response.Substring(7).Trim();
                else if (response.StartsWith("```"))
                    response = response.Substring(3).Trim();
                if (response.EndsWith("```"))
                    response = response.Substring(0, response.LastIndexOf("```")).Trim();

                // Deserialize response to IntentResult
                return JsonConvert.DeserializeObject<IntentResult>(response.Trim());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Intent detection error: {ex.Message}");
                return new IntentResult(); // Defaults to no
            }
        }

        public async Task<(DateTime Start, DateTime End, string Title)?> ExtractEventStartFromPromptAsync(string prompt, string contactName, Company company)
        {
            string systemPrompt = $"""
            You are a helpful assistant that extracts the **start date and time** of an appointment from a sentence. The time and date given are in GMT+3.  
            The current date and time in UTC is {DateTime.UtcNow}.

            Clarification rules:
            - If the user gives only a time like "9", "10", "19", or short forms like "8:0", "9pm", normalize it to **24-hour format with leading zeros and minutes included**, e.g., "08:00", "21:00".
            - If the user provides time with hours and minutes, preserve the minutes.
            - If the user gives a date with day and month only, assume the current year.
            - If the user says "today", use the current date in GMT+3.

            You must return only the UTC ISO 8601 date-time string with no explanation or extra text.  
            If you cannot find both a valid date and time, return only this word: `"invalid"`
            
            """;

            var message = new List<ChatMessage>
                {
                    new ChatMessage { role = "system", Message = systemPrompt },
                    new ChatMessage { role = "user", Message = prompt }
                };

            try
            {
                IModelProvider modelProvider = _RootSettings.AiComputeLocation?.ToLower() == "remote"
                    ? _modelProviderFactory.Create(company.AIApiKey, company.AIModel, company.AIApiUrl)
                    : _modelProviderFactory.Create(null, _RootSettings.LocalAiSettings.Model, _RootSettings.LocalAiSettings.Url);

                string chatPrompt = string.Join("\n", message.Select(m => $"{m.role}: {m.Message}"));
                string result = await modelProvider.GetResponseAsync(chatPrompt);
                string cleaned = result.Trim().Replace("\"", "");

                if (cleaned.Equals("invalid", StringComparison.OrdinalIgnoreCase))
                    return null;

                if (!DateTime.TryParse(cleaned, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var startUtc))
                    return null;

                var end = startUtc.AddMinutes(30);
                var title = $"Appointment for {contactName}";

                return (startUtc, end, title);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AI error while extracting start time: {ex.Message}");
                return null;
            }
        }

        public async Task<string?> ExtractTimeOnlyUtcFromPromptAsync(string prompt, Company company)
        {
                    string systemPrompt = $"""
            You are an AI assistant that extracts the time from a sentence. The user's time zone is GMT+3 assume the time is in 24 hour format unless user stated AM/PM. 
            Convert the extracted time to UTC 24 hour format, and return only the result in HH:mm format —no explanation or extra text.
            """;

                    var message = new List<ChatMessage>
            {
                new ChatMessage { role = "system", Message = systemPrompt },
                new ChatMessage { role = "user", Message = prompt }
            };

            try
            {
                IModelProvider modelProvider = _RootSettings.AiComputeLocation?.ToLower() == "remote"
                    ? _modelProviderFactory.Create(company.AIApiKey, company.AIModel, company.AIApiUrl)
                    : _modelProviderFactory.Create(null, _RootSettings.LocalAiSettings.Model, _RootSettings.LocalAiSettings.Url);

                string chatPrompt = string.Join("\n", message.Select(m => $"{m.role}: {m.Message}"));
                string result = await modelProvider.GetResponseAsync(chatPrompt);
                string cleaned = result.Trim().Replace("\"", "");

                if (cleaned.Equals("invalid", StringComparison.OrdinalIgnoreCase))
                    return null;

                // Parse back to verify format and correct it if needed
                if (TimeSpan.TryParseExact(cleaned, "hh\\:mm", null, out var time))
                    return time.ToString(@"hh\:mm");

                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AI error while extracting time only: {ex.Message}");
                return null;
            }
        }

        public async Task<AppointmentClassificationResult> ClassifyAppointmentRequestAsync(string prompt, Company company)
        {
            string systemPrompt = $"""
Today is {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC.
The user's local time is GMT+3. Convert all interpreted times to UTC.

Use this to interpret relative terms like "tomorrow", "next week", etc.

You are a helpful assistant that classifies appointment-related requests.

Clarification rules:
- If the user provides only a number like "9" or "10", interpret it as a time and expand it to full format "09:00" or "10:00".
- If a time is given in short or partial form (e.g., "8", "8:0"), normalize it to "08:00".
- If the user provides a date with only day and month, assume the current year.
- Always return time in **UTC**, even if the user spoke in local time.
-if user dont want an appointment or meeting the intent is Not_Interesed.

Respond strictly in this format:
intent: <intent>
value: <parsed date/time in ISO 8601 or phrase> (or "none" if not applicable)

Intent options:
- asking_availability
- date_only
- time_only
- date_and_time
-Not_Interesed   
- unknown
""";





            var message = new List<ChatMessage>
    {
        new ChatMessage { role = "system", Message = systemPrompt },
        new ChatMessage { role = "user", Message = prompt }
    };

            try
            {
                IModelProvider modelProvider = _RootSettings.AiComputeLocation?.ToLower() == "remote"
                    ? _modelProviderFactory.Create(company.AIApiKey, company.AIModel, company.AIApiUrl)
                    : _modelProviderFactory.Create(null, _RootSettings.LocalAiSettings.Model, _RootSettings.LocalAiSettings.Url);

                string chatPrompt = string.Join("\n", message.Select(m => $"{m.role}: {m.Message}"));
                string result = await modelProvider.GetResponseAsync(chatPrompt);
                string cleaned = result.Trim().ToLowerInvariant();

                // Simple parse
                var lines = cleaned.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                string intentRaw = lines.FirstOrDefault(l => l.StartsWith("intent:"))?.Split(':')[1].Trim() ?? "unknown";
                string valueRaw = lines.FirstOrDefault(l => l.StartsWith("value:"))?.Split(':')[1].Trim();

                var intent = intentRaw switch
                {
                    "asking_availability" => AppointmentIntent.AskingForAvailability,
                    "date_only" => AppointmentIntent.ProvidedDateOnly,
                    "time_only" => AppointmentIntent.ProvidedTimeOnly,
                    "date_and_time" => AppointmentIntent.ProvidedDateAndTime,
                    "update_appointment" => AppointmentIntent.UpdateAppointment,
                    "not_interesed" => AppointmentIntent.NotInteresed,
                    _ => AppointmentIntent.Unknown
                };

                return new AppointmentClassificationResult
                {
                    Intent = intent,
                    ExtractedValue = valueRaw != "none" ? valueRaw : null
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AI classification error: {ex.Message}");
                return new AppointmentClassificationResult
                {
                    Intent = AppointmentIntent.Unknown,
                    ExtractedValue = null
                };
            }
        }

        //public async Task<int> DeleteAppointmentsByTitleAsync(string contactName, Company company)
        //{
        //    if (!await _GoogleCalendarService.TryInitializeWithCompanyAsync(company, _RootSettings))
        //        throw new Exception("Google Calendar is not initialized or access token is invalid.");

        //    string titleToMatch = $"Appointment for {contactName}";

        //    // Step 1: Get all upcoming events (or all within a reasonable window)
        //    var events = await _GoogleCalendarService.ListEventsAsync(
        //        timeMin: DateTime.UtcNow.AddMonths(-1),
        //        timeMax: DateTime.UtcNow.AddMonths(6) // Adjust range if needed
        //    );

        //    int deletedCount = 0;

        //    // Step 2: Filter by title and delete
        //    foreach (var ev in events)
        //    {
        //        if (ev.Summary?.Equals(titleToMatch, StringComparison.OrdinalIgnoreCase) == true)
        //        {
        //            bool deleted = await _GoogleCalendarService.DeleteEventAsync(ev.Id);
        //            if (deleted)
        //                deletedCount++;
        //        }
        //    }

        //    return deletedCount;
        //}

        public async Task<int> DeleteAppointmentsByContactIdAsync(string contactId, Company company)
        {
            if (!await _GoogleCalendarService.TryInitializeWithCompanyAsync(company, _RootSettings))
                throw new Exception("Google Calendar is not initialized or access token is invalid.");

            // Step 1: Get all upcoming events (adjust time range as needed)
            var events = await _GoogleCalendarService.ListEventsAsync(
                timeMin: DateTime.UtcNow.AddMonths(-1),
                timeMax: DateTime.UtcNow.AddMonths(6)
            );

            int deletedCount = 0;

            // Step 2: Filter events where the contact ID is present in the Description field
            foreach (var ev in events)
            {
                if (ev.Description?.Contains(contactId, StringComparison.OrdinalIgnoreCase) == true)
                {
                    bool deleted = await _GoogleCalendarService.DeleteEventAsync(ev.Id);
                    if (deleted)
                        deletedCount++;
                }
            }

            return deletedCount;
        }


        //private async Task<string> CreateCalendarEventIfReadyAsync(ChatSession session, string From, Company company)
        //{
        //    var details = session.AppointmentDetails;

        //    if (!details.HasDate || !details.HasTime)
        //        return null;

        //    DateTime start = details.Date.Value.ToDateTime(details.Time.Value);
        //    DateTime end = start.AddMinutes(30);

        //    var gmtPlus3 = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
        //        ? TimeZoneInfo.FindSystemTimeZoneById("Israel Standard Time")
        //        : TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem");

        //    DateTime startGmt3 = TimeZoneInfo.ConvertTimeFromUtc(start, gmtPlus3);
        //    DateTime endGmt3 = TimeZoneInfo.ConvertTimeFromUtc(end, gmtPlus3);

        //    if (start.Minute != 0 && start.Minute != 30)
        //        return "Please choose a time that starts exactly on the hour or half-hour (e.g., 13:00 or 13:30).";

        //    bool initialized = await _GoogleCalendarService.TryInitializeWithCompanyAsync(company, _RootSettings);
        //    if (!initialized)
        //        return "Google Calendar is not linked or the access token expired. Please link your Google account.";

        //    var existingEvents = await _GoogleCalendarService.ListEventsAsync(start, end);

        //    bool hasConflict = existingEvents.Any(e =>
        //        e.Start?.DateTime.HasValue == true &&
        //        e.End?.DateTime.HasValue == true &&
        //        (
        //            (startGmt3 >= e.Start.DateTime.Value && startGmt3 < e.End.DateTime.Value) ||
        //            (endGmt3 > e.Start.DateTime.Value && endGmt3 <= e.End.DateTime.Value) ||
        //            (startGmt3 <= e.Start.DateTime.Value && endGmt3 >= e.End.DateTime.Value)
        //        ));

        //    if (hasConflict)
        //    {
        //        // Helper to get busy time ranges within a period
        //        async Task<List<(DateTime Start, DateTime End)>> GetBusyRangesAsync(DateTime from, DateTime to)
        //        {
        //            var events = await _GoogleCalendarService.ListEventsAsync(from, to);
        //            return events
        //                .Where(e => e.Start?.DateTime.HasValue == true && e.End?.DateTime.HasValue == true)
        //                .Select(e => (e.Start.DateTime.Value, e.End.DateTime.Value))
        //                .OrderBy(e => e.Item1)
        //                .ToList();
        //        }

        //        // Find available slots within a given range that do not overlap busyRanges
        //        List<string> FindAvailableSlots(List<(DateTime Start, DateTime End)> busyRanges, DateTime rangeStart, DateTime rangeEnd, int maxSlots, bool ascending = true)
        //        {
        //            var slots = new List<string>();
        //            DateTime currentTime = rangeStart;

        //            // Ensure currentTime is rounded to nearest hour or half hour
        //            currentTime = new DateTime(currentTime.Year, currentTime.Month, currentTime.Day, currentTime.Hour, (currentTime.Minute < 30 ? 0 : 30), 0);

        //            while (slots.Count < maxSlots && (ascending ? currentTime < rangeEnd : currentTime > rangeEnd))
        //            {
        //                DateTime slotStart = currentTime;
        //                DateTime slotEnd = slotStart.AddMinutes(30);

        //                bool overlaps = busyRanges.Any(b =>
        //                    (slotStart >= b.Start && slotStart < b.End) ||
        //                    (slotEnd > b.Start && slotEnd <= b.End) ||
        //                    (slotStart <= b.Start && slotEnd >= b.End));

        //                if (!overlaps)
        //                {
        //                    slots.Add($"{slotStart:dddd, dd MMM yyyy HH:mm} - {slotEnd:HH:mm}");
        //                }

        //                currentTime = ascending ? currentTime.AddMinutes(30) : currentTime.AddMinutes(-30);
        //            }

        //            if (!ascending) slots.Reverse(); // reverse for chronological order before the start time

        //            return slots;
        //        }

        //        // Define search ranges for slots before and after the requested time (e.g., 1 day before and after)
        //        DateTime searchStartBefore = startGmt3.AddDays(-1);
        //        DateTime searchEndBefore = startGmt3;

        //        DateTime searchStartAfter = endGmt3;
        //        DateTime searchEndAfter = endGmt3.AddDays(1);

        //        var busyBefore = await GetBusyRangesAsync(searchStartBefore, searchEndBefore);
        //        var busyAfter = await GetBusyRangesAsync(searchStartAfter, searchEndAfter);

        //        // Find 2 available slots before and 2 after
        //        var availableBefore = FindAvailableSlots(busyBefore, searchEndBefore.AddMinutes(-30), searchStartBefore, 2, ascending: false);
        //        var availableAfter = FindAvailableSlots(busyAfter, searchStartAfter, searchEndAfter, 2, ascending: true);

        //        if (availableBefore.Count == 0 && availableAfter.Count == 0)
        //            return "❌ No available dates found around this time. Please contact customer service directly.";

        //        var message = "This time slot is already booked. Here are some available time slots:\n";

        //        if (availableBefore.Count > 0)
        //            message += "⏮️ Earlier:\n" + string.Join("\n", availableBefore.Select(s => $"🕒 {s}")) + "\n";

        //        if (availableAfter.Count > 0)
        //            message += "⏭️ Later:\n" + string.Join("\n", availableAfter.Select(s => $"🕒 {s}"));

        //        return message;
        //    }

        //    string title = $"Appointment with {session.UserFullName}";

        //    await DeleteAppointmentsByContactIdAsync(From, company);

        //    var createdEvent = await _GoogleCalendarService.CreateEventAsync(
        //        title: title,
        //        start: start,
        //        end: end,
        //        location: "Office / Online",
        //        contact: From
        //    );

        //    session.AppointmentDetails = new AppointmentDetails();
        //    session.Intent.is_appointment_request = "no";

        //    return $"✅ New appointment created!\n\n📅 Title: {title}\n🕒 Start: {startGmt3:HH:mm} ({startGmt3:dd/MM/yyyy})\n🕕 End: {endGmt3:HH:mm} ({endGmt3:dd/MM/yyyy})";
        //}

        private async Task<string> CreateCalendarEventIfReadyAsync(ChatSession session, string From, Company company)
        {
            var details = session.AppointmentDetails;

            if (!details.HasDate || !details.HasTime)
                return null;

            DateTime start = details.Date.Value.ToDateTime(details.Time.Value);
            DateTime end = start.AddMinutes(30);

            // Get calendar timezone string from calendar metadata
            var calendarId = company.GoogleCalendarId;
            if (string.IsNullOrEmpty(calendarId))
                return "This company has no linked Google Calendar. Please connect Google Calendar first.";
            
            bool initialized = await _GoogleCalendarService.TryInitializeWithCompanyAsync(company, _RootSettings);
            if (!initialized)
                return "Google Calendar is not linked or the access token expired. Please link your Google account.";

            var calendar = await _GoogleCalendarService.GetCalendarAsync(calendarId);
            string calendarIanaTzId = calendar.TimeZone;

            // Map IANA → Windows ID if needed
            // Convert IANA → Windows ID if on Windows
            string timeZoneId = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? TZConvert.IanaToWindows(calendarIanaTzId)
                : calendarIanaTzId;

            // Create the TimeZoneInfo object first
            var calendarTimeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

            // Then call the method
            var result = GetCustomerServiceAvailability(start, end, timeZoneId, company);

            if (!result.IsAvailable)
            {
                if (result.AvailableRanges != null && result.AvailableRanges.Any())
                {
                    string dayName = TimeZoneInfo.ConvertTimeFromUtc(start, calendarTimeZone).ToString("dddd");

                    string hours = string.Join(", ", result.AvailableRanges.Select(r =>
                        $"{r.Start:hh\\:mm} - {r.End:hh\\:mm}"));

                    return $"Sorry, customer service is not available during these hours. Available hours on {dayName} are: {hours}.";
                }
                else
                {
                    return "Sorry, customer service is closed today.";
                }
            }

            // Now it's safe to convert times if needed
            DateTime startInCalendarTz = TimeZoneInfo.ConvertTimeFromUtc(start, calendarTimeZone);
            DateTime endInCalendarTz = TimeZoneInfo.ConvertTimeFromUtc(end, calendarTimeZone);




            if (start.Minute != 0 && start.Minute != 30)
                return "Please choose a time that starts exactly on the hour or half-hour (e.g., 13:00 or 13:30).";

           

            var existingEvents = await _GoogleCalendarService.ListEventsAsync(start, end);

            bool hasConflict = existingEvents.Any(e =>
                e.Start?.DateTime.HasValue == true &&
                e.End?.DateTime.HasValue == true &&
                (
                    (startInCalendarTz >= e.Start.DateTime.Value && startInCalendarTz < e.End.DateTime.Value) ||
                    (endInCalendarTz > e.Start.DateTime.Value && endInCalendarTz <= e.End.DateTime.Value) ||
                    (startInCalendarTz <= e.Start.DateTime.Value && endInCalendarTz >= e.End.DateTime.Value)
                ));

            if (hasConflict)
            {
                // Helper to get busy time ranges within a period
                async Task<List<(DateTime Start, DateTime End)>> GetBusyRangesAsync(DateTime from, DateTime to)
                {
                    var events = await _GoogleCalendarService.ListEventsAsync(from, to);
                    return events
                        .Where(e => e.Start?.DateTime.HasValue == true && e.End?.DateTime.HasValue == true)
                        .Select(e => (e.Start.DateTime.Value, e.End.DateTime.Value))
                        .OrderBy(e => e.Item1)
                        .ToList();
                }

                // Find available slots within a given range that do not overlap busyRanges
                List<string> FindAvailableSlots(List<(DateTime Start, DateTime End)> busyRanges, DateTime rangeStart, DateTime rangeEnd, int maxSlots, bool ascending = true)
                {
                    var slots = new List<string>();
                    DateTime currentTime = rangeStart;

                    // Ensure currentTime is rounded to nearest hour or half hour
                    currentTime = new DateTime(currentTime.Year, currentTime.Month, currentTime.Day, currentTime.Hour, (currentTime.Minute < 30 ? 0 : 30), 0);

                    while (slots.Count < maxSlots && (ascending ? currentTime < rangeEnd : currentTime > rangeEnd))
                    {
                        DateTime slotStart = currentTime;
                        DateTime slotEnd = slotStart.AddMinutes(30);

                        bool overlaps = busyRanges.Any(b =>
                            (slotStart >= b.Start && slotStart < b.End) ||
                            (slotEnd > b.Start && slotEnd <= b.End) ||
                            (slotStart <= b.Start && slotEnd >= b.End));

                        if (!overlaps)
                        {
                            slots.Add($"{slotStart:dddd, dd MMM yyyy HH:mm} - {slotEnd:HH:mm}");
                        }

                        currentTime = ascending ? currentTime.AddMinutes(30) : currentTime.AddMinutes(-30);
                    }

                    if (!ascending) slots.Reverse(); // reverse for chronological order before the start time

                    return slots;
                }

                // Define search ranges for slots before and after the requested time (e.g., 1 day before and after)
                DateTime searchStartBefore = startInCalendarTz.AddDays(-1);
                DateTime searchEndBefore = startInCalendarTz;

                DateTime searchStartAfter = endInCalendarTz;
                DateTime searchEndAfter = endInCalendarTz.AddDays(1);

                var busyBefore = await GetBusyRangesAsync(searchStartBefore, searchEndBefore);
                var busyAfter = await GetBusyRangesAsync(searchStartAfter, searchEndAfter);

                // Find 2 available slots before and 2 after
                var availableBefore = FindAvailableSlots(busyBefore, searchEndBefore.AddMinutes(-30), searchStartBefore, 2, ascending: false);
                var availableAfter = FindAvailableSlots(busyAfter, searchStartAfter, searchEndAfter, 2, ascending: true);

                if (availableBefore.Count == 0 && availableAfter.Count == 0)
                    return "❌ No available dates found around this time. Please contact customer service directly.";

                var message = "This time slot is already booked. Here are some available time slots:\n";

                if (availableBefore.Count > 0)
                    message += "⏮️ Earlier:\n" + string.Join("\n", availableBefore.Select(s => $"🕒 {s}")) + "\n";

                if (availableAfter.Count > 0)
                    message += "⏭️ Later:\n" + string.Join("\n", availableAfter.Select(s => $"🕒 {s}"));

                return message;
            }

            string title = $"Appointment with {session.UserFullName}";

            await DeleteAppointmentsByContactIdAsync(From, company);

            var createdEvent = await _GoogleCalendarService.CreateEventAsync(
                title: title,
                start: start,
                end: end,
                location: "Office / Online",
                contact: From
            );

            session.AppointmentDetails = new AppointmentDetails();
            session.Intent.is_appointment_request = "no";

            return $"✅ New appointment created!\n\n📅 Title: {title}\n🕒 Start: {startInCalendarTz:HH:mm} ({startInCalendarTz:dd/MM/yyyy})\n🕕 End: {endInCalendarTz:HH:mm} ({endInCalendarTz:dd/MM/yyyy})";
        }

        public AvailabilityResult GetCustomerServiceAvailability(
    DateTime startTimeUtc,
    DateTime endTimeUtc,
    string timeZoneId,
    Company company)
        {
            // Find the TimeZoneInfo from the string ID
            TimeZoneInfo timeZone;
            try
            {
                timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            }
            catch (TimeZoneNotFoundException)
            {
                return new AvailabilityResult { IsAvailable = false };
            }
            catch (InvalidTimeZoneException)
            {
                return new AvailabilityResult { IsAvailable = false };
            }

            // Convert UTC times to local company timezone
            var localStart = TimeZoneInfo.ConvertTimeFromUtc(startTimeUtc, timeZone);
            var localEnd = TimeZoneInfo.ConvertTimeFromUtc(endTimeUtc, timeZone);

            // Make sure the appointment is on the same day
            if (localStart.Date != localEnd.Date)
                return new AvailabilityResult { IsAvailable = false };

            // Get the working hours for the day
            var dayEntry = company.CustomerServiceHours?
                .FirstOrDefault(e => e.Day == localStart.DayOfWeek);

            if (dayEntry == null || dayEntry.TimeRanges == null || !dayEntry.TimeRanges.Any())
                return new AvailabilityResult { IsAvailable = false, AvailableRanges = new List<TimeRange>() };

            // Check if appointment fits into any time range
            bool isAvailable = dayEntry.TimeRanges.Any(range =>
                localStart.TimeOfDay >= range.Start && localEnd.TimeOfDay <= range.End);

            return new AvailabilityResult
            {
                IsAvailable = isAvailable,
                AvailableRanges = dayEntry.TimeRanges
            };
        }

        



        private async Task<string> SendToMistral(List<ChatMessage> chatHistory, string From, Company company)
        {
            var userMsg = chatHistory.Last();
            var messages = new List<Dictionary<string, string>>();

            //check if user was in appointment sceduling before(if there is any other intend letch check again)
            if ((chatSessions[From].Intent == null || !chatSessions[From].Intent.IsAppointmentRequest)&&(
                (chatSessions[From].Intent == null || !chatSessions[From].Intent.IsHumanRequest)||
                (chatSessions[From].Intent == null || !chatSessions[From].Intent.IsCustomerServiceRequest) ||
                (chatSessions[From].Intent == null || !chatSessions[From].Intent.IsProductQuery)))
            {
                // Run single intent detection call
                chatSessions[From].Intent = await DetectUserIntentAsync(userMsg.Message, company);
            }

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("\n--- Asking AI (Intent Detection) ---");
            Console.WriteLine(JsonConvert.SerializeObject(chatSessions[From].Intent, Formatting.Indented));
            Console.WriteLine("-----------------------------------\n");
            Console.ResetColor();

            string context = "";
            
                // If intent is product query then bring context
                if (chatSessions[From].Intent.IsProductQuery)
            {
                var platforms = await _mongoDbService.GetPlatformsFromQueryAsync(userMsg.Message, company.CompanyId.ToString());
                chatSessions[From].LastRelevantProducts = _embeddingService.GetTopRelevantProducts(company.CompanyId.ToString(), userMsg.Message, platforms);



                chatSessions[From].LastRelevantProducts = _embeddingService.GetTopRelevantProducts(company.CompanyId.ToString(), userMsg.Message, platforms);

                await _mongoDbService.IncrementProductRequestCountAsync(chatSessions[From].LastRelevantProducts.First().Id);
                
                context = BuildContextFromRelevantProducts(chatSessions[From].LastRelevantProducts ?? new List<Product>());
            }
                else if (chatSessions[From].Intent.IsCustomerServiceRequest)
                {
                return company.CustomerServiceRequestResponce;
                }
                    else if (chatSessions[From].Intent.IsHumanRequest)
                    {
                        return company.HumanRequestResponce;
                    }
            else if (chatSessions[From].Intent.IsAppointmentRequest)
            {
                var classification = await ClassifyAppointmentRequestAsync(userMsg.Message, company);
                var intent = classification.Intent;
                var extractedValue = classification.ExtractedValue;

                chatSessions[From].AppointmentDetails ??= new AppointmentDetails();

                switch (intent)
                {
                    case AppointmentIntent.AskingForAvailability:
                       
                        return "Sure! Let me know what days or times you're considering, and I'll check what's available.";

                    case AppointmentIntent.ProvidedDateOnly:
                        if (DateTime.TryParse(extractedValue, out DateTime parsedDate))
                        {
                            chatSessions[From].AppointmentDetails.Date = DateOnly.FromDateTime(parsedDate);
                            chatSessions[From].AppointmentDetails.HasDate = true;
                        }
                        else
                        {
                            Console.WriteLine($"⚠️ Failed to parse date from: {extractedValue}");
                            return "I couldn't understand the date you mentioned. Please specify it like '9 AM' or '14:30'.";
                        }


                        // Check if we now have both
                        if (chatSessions[From].AppointmentDetails.HasDate && chatSessions[From].AppointmentDetails.HasTime)
                            return await CreateCalendarEventIfReadyAsync(chatSessions[From], From, company);

                        return "Got the date! Can you also tell me what time you'd like the appointment to be?";

                    case AppointmentIntent.ProvidedTimeOnly:
                        //todo replace this
                        var extractedValue2 = await ExtractTimeOnlyUtcFromPromptAsync(userMsg.Message, company);

                        if (DateTime.TryParse(extractedValue2, out DateTime parsedTime))
                        {
                            chatSessions[From].AppointmentDetails.Time = TimeOnly.FromDateTime(parsedTime);
                            chatSessions[From].AppointmentDetails.HasTime = true;
                        }
                        else {
                            Console.WriteLine($"⚠️ Failed to parse time from: {extractedValue}");
                            return "I couldn't understand the time you mentioned. Please specify it like '9 AM' or '14:30'.";
                        }


                        // Check if we now have both
                        if (chatSessions[From].AppointmentDetails.HasDate && chatSessions[From].AppointmentDetails.HasTime)
                            return await CreateCalendarEventIfReadyAsync(chatSessions[From], From, company);

                        return "Got the time! Can you also tell me what date you'd like the appointment on?";

                    case AppointmentIntent.ProvidedDateAndTime:
                        var result = await ExtractEventStartFromPromptAsync(userMsg.Message, From, company);
                        if (result == null)
                        {
                            return "Could not extract a valid date and time. Please make sure to include both.";
                        }

                        var (start, end, title) = result.Value;

                        chatSessions[From].AppointmentDetails.Time = TimeOnly.FromDateTime(start);
                        chatSessions[From].AppointmentDetails.HasTime = true;

                        chatSessions[From].AppointmentDetails.Date = DateOnly.FromDateTime(start);
                        chatSessions[From].AppointmentDetails.HasDate = true;

                        return await CreateCalendarEventIfReadyAsync(chatSessions[From], From, company);

                    case AppointmentIntent.NotInteresed:
                        chatSessions[From].AppointmentDetails = new AppointmentDetails();
                        chatSessions[From].Intent.is_appointment_request = "no";
                        return "sure, what can i help you with then?";
                    default:
                        return "I'm not sure what you meant. Could you clarify the date, time, or request for the appointment?, if you don't want an appointment just say you don't want an appointment";
                }
            }

            context = BuildContextFromRelevantProducts(chatSessions[From].LastRelevantProducts ?? new List<Product>());

            TimeZoneInfo israelTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Israel Standard Time");
            DateTime israelTime = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, israelTimeZone);
            string israelTimeString = israelTime.ToString("dddd, yyyy-MM-dd HH:mm");

            string systemMessage = company.SalesSystemPromptTemplate
                                        .Replace("{SelectedName}", chatSessions[From].LastSelectedName)
                                        .Replace("{MaxResponseTokens}", MaxResponseTokens.ToString())
                                        .Replace("{Context}", context)
                                        .Replace("{TimeInIsrael}", israelTimeString);

            messages.Add(new() { { "role", "system" }, { "content", systemMessage } });

            foreach (var msg in chatHistory.TakeLast(4))
            {
                string role = msg.role?.ToLowerInvariant();
                string content = msg.Message.Trim();

                if (role == "user")
                    messages.Add(new() { { "role", "user" }, { "content", content } });
                else if (role == "salesperson")
                    messages.Add(new() { { "role", "salesperson" }, { "content", content } });
            }

            // Initialize modelProvider based on AI mode (remote or local)
            IModelProvider modelProvider;

            try
            {
                // Check if AI mode is remote or local
                if (_RootSettings.AiComputeLocation?.ToLower() == "remote")
                {
                    modelProvider = _modelProviderFactory.Create(company.AIApiKey, company.AIModel, company.AIApiUrl);
                }
                else
                {
                    modelProvider = _modelProviderFactory.Create(null, _RootSettings.LocalAiSettings.Model, _RootSettings.LocalAiSettings.Url);
                }

                // Build the request body
                var requestBody = new
                {
                    model = modelProvider.IsRemote ? company.AIModel : _RootSettings.LocalAiSettings.Model,
                    messages,
                    temperature = 0.0
                };

                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("\n--- SENDING TO AI ---");
                Console.WriteLine(JsonConvert.SerializeObject(requestBody, Formatting.Indented));
                Console.WriteLine("--------------------------\n");
                Console.ResetColor();

                // Construct prompt and get response
                string prompt = string.Join("\n", messages.Select(m => $"{m["role"]}: {m["content"]}"));
                return await modelProvider.GetResponseAsync(prompt);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AI provider error: {ex.Message}");
                return "AI error.";
            }
        }


        public static async Task<HttpResponseMessage> RetryWithExponentialBackoff(Func<Task<HttpResponseMessage>> operation,int maxRetries = 10,int initialDelayMs = 30)
        {
            int retryCount = 0;
            int delay = initialDelayMs;

            while (retryCount < maxRetries)
            {
                HttpResponseMessage response = await operation();

                if (response.IsSuccessStatusCode)
                    return response;

                // Retry on transient errors
                if ((int)response.StatusCode == 429 || // Too many requests
                    (int)response.StatusCode >= 500)   // Server errors
                {
                    Console.WriteLine($"Transient error: {response.StatusCode}. Retrying in {delay} ms...");
                    await Task.Delay(delay);
                    delay *= 2; // exponential backoff
                    retryCount++;
                }
                else
                {
                    // For non-transient errors, return immediately
                    return response;
                }
            }
            throw new Exception("Max retries exceeded.");
        }

       



        private static string BuildContextFromRelevantProducts(List<Product> products)
        {
            StringBuilder context = new();
            context.Append("offer this products for this query: ");
            foreach (var p in products)
            {
                context.AppendLine($"- {p.Name} -product Description: {p.Description} ({p.Category}/{p.SubCategory}) – {p.Price} ILS");
                context.AppendLine($"  Link: '<{p.Link}>' ");
            }
            return context.ToString();
        }
        private void OnShutdown()
        {
            Console.WriteLine("Application is shutting down...");
            _host.StopAsync().Wait();
        }
    }

    [ApiController]
    [Route("api/chat")]
    public class ChatApiController : ControllerBase
    {
        private readonly MetaController _metaController;

        public ChatApiController(MetaController metaController)
        {
            _metaController = metaController;
        }

        public class ChatMessage
        {
            public string UserId { get; set; }
            public string Platform { get; set; }
            public string PageId { get; set; }
            public string Message { get; set; }
            public string CompanyId { get; set; }
        }

        [HttpPost]
        public async Task<IActionResult> Post([FromBody] ChatMessage input)
        {
            var response = await _metaController.HandleIncomingMessageAsync(
                input.UserId, input.Message, input.Platform, input.PageId);

            return Ok(new { reply = response });
        }
    }

}
