using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Google.Apis.Util.Store;
using MetaChatbot.Models;
using WhatsAppChatbot.Settings;

namespace MetaChatbot.Services
{
    public class GoogleCalendarService
    {
        private readonly string[] Scopes = { CalendarService.Scope.Calendar };
        private const string ApplicationName = "MetaChatbot";
        private CalendarService _calendarService;
        private RootSettings _RootSettings;

        public async Task InitializeWithTokenAsync(TokenResponse token, IAuthorizationCodeFlow flow, RootSettings settings)
        {
            var credential = new UserCredential(flow, "some-user-id", token);
            _RootSettings = settings;

            _calendarService = new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "MetaChatbot Calendar Integration"
            });
        }

        public async Task<bool> TryInitializeWithCompanyAsync(Company company, RootSettings settings)
        {
            _RootSettings = settings;
            if (string.IsNullOrEmpty(company.GoogleCalendarAccessToken) ||
                string.IsNullOrEmpty(company.GoogleCalendarRefreshToken) ||
                !company.GoogleCalendarTokenExpiry.HasValue ||
                company.GoogleCalendarTokenExpiry.Value <= DateTime.UtcNow)
            {
                return false; // tokens missing or expired
            }

            var token = new TokenResponse
            {
                AccessToken = company.GoogleCalendarAccessToken,
                RefreshToken = company.GoogleCalendarRefreshToken,
                ExpiresInSeconds = (long)(company.GoogleCalendarTokenExpiry.Value - DateTime.UtcNow).TotalSeconds,
                IssuedUtc = DateTime.UtcNow.AddSeconds(-3600) // roughly 1 hour ago
            };

            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _RootSettings.Google.ClientId,
                    ClientSecret = _RootSettings.Google.ClientSecret
                },
                Scopes = Scopes
            });

            await InitializeWithTokenAsync(token, flow, _RootSettings);

            return true;
        }



        public async Task<IList<Event>> GetAllEventsAsync()
        {
            var request = _calendarService.Events.List("primary");

            // Set to 1 year ago from today
            request.TimeMin = DateTime.Today.AddYears(-1);

            // Optional: Set far future to limit result
            request.TimeMax = DateTime.Today.AddYears(1);

            request.ShowDeleted = false;
            request.SingleEvents = true;
            request.MaxResults = 2500; // Increase limit if needed
            request.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;

            var events = await request.ExecuteAsync();
            return events.Items;
        }


        public async Task<Event> CreateEventAsync(string title, DateTime start, DateTime end, string location, string contact)
        {
            var newEvent = new Event
            {
                Summary = title,
                Start = new EventDateTime
                {
                    DateTimeDateTimeOffset = new DateTimeOffset(start, TimeSpan.Zero)
                },
                End = new EventDateTime
                {
                    DateTimeDateTimeOffset = new DateTimeOffset(end, TimeSpan.Zero)
                },
                Location = location,
                Description = $"Contact: {contact}"
            };

            var request = _calendarService.Events.Insert(newEvent, "primary");
            return await request.ExecuteAsync();
        }

        public async Task<Calendar> GetCalendarAsync(string calendarId)
        {
            if (_calendarService == null)
            {
                throw new InvalidOperationException("Google CalendarService is not initialized. Please call InitializeWithTokenAsync or TryInitializeWithCompanyAsync first.");
            }

            try
            {
                var request = _calendarService.Calendars.Get(calendarId);
                var calendar = await request.ExecuteAsync();
                return calendar;
            }
            catch (Exception ex)
            {
                // You can also log the error properly here or rethrow if needed
                Console.WriteLine($"Error fetching calendar: {ex.Message}");
                return null;
            }
        }



        public async Task<bool> DeleteEventAsync(string eventId)
        {
            try
            {
                var request = _calendarService.Events.Delete("primary", eventId);
                await request.ExecuteAsync();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> UpdateEventAsync(string eventId, string title, DateTime start, DateTime end, string location, string contact)
        {
            try
            {
                var existingEvent = await _calendarService.Events.Get("primary", eventId).ExecuteAsync();

                existingEvent.Summary = title;
                existingEvent.Start = new EventDateTime
                {
                    DateTimeDateTimeOffset = new DateTimeOffset(start, TimeSpan.Zero)
                };
                existingEvent.End = new EventDateTime
                {
                    DateTimeDateTimeOffset = new DateTimeOffset(end, TimeSpan.Zero)
                };
                existingEvent.Location = location;
                existingEvent.Description = $"Contact: {contact}";

                var updateRequest = _calendarService.Events.Update(existingEvent, "primary", eventId);
                await updateRequest.ExecuteAsync();

                return true;
            }
            catch
            {
                return false;
            }
        }

        public async Task<string> TryScheduleAppointmentAsync(
    Company company,
    string eventTitle,
    DateTime start,
    DateTime end,
    string contact)
        {
            // 1. Validate token presence and expiry
            if (string.IsNullOrEmpty(company.GoogleCalendarAccessToken) ||
                string.IsNullOrEmpty(company.GoogleCalendarRefreshToken) ||
                !company.GoogleCalendarTokenExpiry.HasValue ||
                company.GoogleCalendarTokenExpiry.Value <= DateTime.UtcNow)
            {
                return $"Please authorize Google Calendar access by visiting: https://yourdomain.com/Calendar/{company.CompanyId}";
            }

            // 2. Create TokenResponse
            var token = new TokenResponse
            {
                AccessToken = company.GoogleCalendarAccessToken,
                RefreshToken = company.GoogleCalendarRefreshToken,
                ExpiresInSeconds = (long)(company.GoogleCalendarTokenExpiry.Value - DateTime.UtcNow).TotalSeconds,
                IssuedUtc = DateTime.UtcNow.AddSeconds(-3600) // approximate issue time
            };

            // 3. Initialize OAuth flow
            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _RootSettings.Google.ClientId,
                    ClientSecret = _RootSettings.Google.ClientSecret
                },
                Scopes = new[] { CalendarService.Scope.Calendar }
            });

            // 4. Create credentials and initialize calendar service
            var credential = new UserCredential(flow, company.CompanyId.ToString(), token);
            await InitializeWithCredentialAsync(credential);

            // 5. Create the calendar event
            var createdEvent = await CreateEventAsync(
                title: eventTitle,
                start: start,
                end: end,
                location: "Office / Online",
                contact: contact
            );

            return $"Appointment \"{eventTitle}\" scheduled successfully on {start.ToLocalTime():f}. You’ll receive a calendar invitation.";
        }

        public async Task InitializeWithCredentialAsync(UserCredential credential)
        {
            _calendarService = new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "MetaChatbot Calendar Integration"
            });

            await Task.CompletedTask; // Just for async consistency; no real async work here.
        }

        public async Task<IList<Google.Apis.Calendar.v3.Data.Event>> ListEventsAsync(DateTime timeMin, DateTime timeMax)
        {
            // Ensure these are UTC
            timeMin = DateTime.SpecifyKind(timeMin, DateTimeKind.Utc);
            timeMax = DateTime.SpecifyKind(timeMax, DateTimeKind.Utc);

            var request = _calendarService.Events.List("primary");
            request.TimeMin = timeMin;
            request.TimeMax = timeMax;
            request.ShowDeleted = false;
            request.SingleEvents = true;
            request.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;

            var events = await request.ExecuteAsync();
            return events.Items;
        }


        public async Task<bool> HasEventConflictAsync(DateTime startUtc, DateTime endUtc)
        {
            var events = await ListEventsAsync(startUtc, endUtc);

            return events.Any(e =>
                e.Start.DateTime.HasValue &&
                e.End.DateTime.HasValue &&
                !(e.End.DateTime.Value <= startUtc || e.Start.DateTime.Value >= endUtc)
            );
        }

       


        // Add methods to create/update/delete appointments
    }
}