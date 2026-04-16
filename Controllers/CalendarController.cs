using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Calendar.v3;
using Google.Apis.Util.Store;
using Microsoft.AspNetCore.Mvc;
using MetaChatbot.Services;
using WhatsAppChatbot.Settings;
using Google.Apis.Util;
using Google.Apis.Calendar.v3.Data;
using Microsoft.AspNetCore.Authorization;
using Google.Apis.Auth.OAuth2.Requests;
using Google.Apis.Services;

namespace MetaChatbot.Controllers
{
    [Authorize]
    public class CalendarController : Controller
    {
        private readonly GoogleCalendarService _calendarService;
        private readonly RootSettings _RootSettings;
        private readonly MongoDbService _mongoDbService;

        public CalendarController(GoogleCalendarService calendarService, MongoDbService mongoDbService, RootSettings settings)
        {
            _calendarService = calendarService;
            _RootSettings = settings;
            _mongoDbService = mongoDbService;
        }

        // Calendar view by companyId
        [HttpGet("/Calendar")]
        public async Task<IActionResult> Index()
        {
            string companyId = User.FindFirst("CompanyId")?.Value;
            if (string.IsNullOrEmpty(companyId))
                return Unauthorized("Company ID not found in user claims.");

            var company = await _mongoDbService.GetCompanyByIdAsync(companyId);
            if (company == null)
                return NotFound("Company not found.");

            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _RootSettings.Google.ClientId,
                    ClientSecret = _RootSettings.Google.ClientSecret
                },
                Scopes = new[] { CalendarService.Scope.Calendar },
                DataStore = new MongoDbTokenDataStore(_mongoDbService, companyId)
            });

            var token = await flow.LoadTokenAsync(company.CompanyId.ToString(), CancellationToken.None);

            if (token == null || token.IsExpired(SystemClock.Default))
            {
                var redirectUri = Url.Action("OAuth2Callback", "Calendar", null, Request.Scheme).ToLower();
                var authRequest = flow.CreateAuthorizationCodeRequest(redirectUri);
                authRequest.State = companyId;

                if (authRequest is GoogleAuthorizationCodeRequestUrl googleAuthRequest)
                {
                    googleAuthRequest.AccessType = "offline";
                    googleAuthRequest.Prompt = "consent";
                }

                return Redirect(authRequest.Build().ToString());
            }

            await _calendarService.InitializeWithTokenAsync(token, flow, _RootSettings);
            ViewData["CompanyId"] = companyId;
            return View("Calendar", company);
        }



        // OAuth2 callback for Google authentication
        [HttpGet("/Calendar/OAuth2Callback")]
        public async Task<IActionResult> OAuth2Callback(string code, string state)
        {
            if (string.IsNullOrEmpty(code))
                return BadRequest("Missing authorization code.");

            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = _RootSettings.Google.ClientId,
                    ClientSecret = _RootSettings.Google.ClientSecret
                },
                Scopes = new[] { CalendarService.Scope.Calendar },
                DataStore = new MongoDbTokenDataStore(_mongoDbService, state)
            });

            var redirectUri = Url.Action("OAuth2Callback", "Calendar", null, Request.Scheme).ToLower();
            var token = await flow.ExchangeCodeForTokenAsync(state, code, redirectUri, CancellationToken.None);

            var company = await _mongoDbService.GetCompanyByIdAsync(state);
            if (company == null)
                return NotFound("Company not found.");

            await _calendarService.InitializeWithTokenAsync(token, flow, _RootSettings);

            var calendarService = new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = new UserCredential(flow, state, token),
                ApplicationName = "MetaChatbot Calendar Integration"
            });

            var calendarList = await calendarService.CalendarList.List().ExecuteAsync();
            var primaryCalendar = calendarList.Items.FirstOrDefault(c => c.Primary == true);

            if (primaryCalendar != null)
            {
                company.GoogleCalendarId = primaryCalendar.Id;

                await _mongoDbService.UpdateCompanyAsync(company);
                await _mongoDbService.SaveGoogleCalendarTokensAsync(
                    state,
                    token.AccessToken,
                    token.RefreshToken,
                    token.ExpiresInSeconds.HasValue
                        ? DateTime.UtcNow.AddSeconds(token.ExpiresInSeconds.Value)
                        : DateTime.UtcNow.AddHours(1)
                );
            }

            // ✅ Redirect to clean /Calendar endpoint
            return RedirectToAction("Index");
        }




        // Endpoint to fetch upcoming events for FullCalendar
        [HttpGet("/Calendar/Events")]
        public async Task<IActionResult> Events()
        {
            var events = await _calendarService.GetAllEventsAsync(); // ← changed from "GetUpcomingEventsAsync"

            var formatted = events.Select(ev => new
            {
                id = ev.Id,
                title = ev.Summary,
                start = ev.Start?.DateTime ?? DateTime.Parse(ev.Start?.Date),
                end = ev.End?.DateTime ?? DateTime.Parse(ev.End?.Date),
                location = ev.Location,
                extendedProps = new
                {
                    contact = ExtractContact(ev.Description)
                }
            });

            return Json(formatted);
        }


        // Helper method to extract contact from the description
        private string ExtractContact(string description)
        {
            if (string.IsNullOrWhiteSpace(description))
                return "";

            const string prefix = "Contact: ";
            if (description.StartsWith(prefix))
                return description.Substring(prefix.Length).Trim();

            return description.Trim();
        }


        [HttpPost("/Calendar/CreateEvent")]
        public async Task<IActionResult> CreateEvent([FromBody] CreateEventRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.Title))
                return BadRequest("Invalid event data.");

            try
            {
                var createdEvent = await _calendarService.CreateEventAsync(
                    request.Title,
                    request.Start,
                    request.End,
                    request.Location,
                    request.Contact);

                return Ok(new { eventId = createdEvent.Id });
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error adding event: {ex.Message}");
            }
        }


        [HttpDelete("/Calendar/DeleteEvent/{eventId}")]
        public async Task<IActionResult> DeleteEvent(string eventId)
        {
            try
            {
                await _calendarService.DeleteEventAsync(eventId);
                return Ok();
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message); // helpful for debugging
            }
        }

        [HttpPut("/Calendar/EditEvent")]
        public async Task<IActionResult> EditEvent([FromBody] EditEventRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.EventId))
                return BadRequest("Invalid event data.");

            var success = await _calendarService.UpdateEventAsync(
                request.EventId,
                request.Title,
                request.Start,
                request.End,
                request.Location,
                request.Contact);

            if (success)
                return Ok();
            else
                return StatusCode(500, "Failed to update event");
        }

        

    }

    public class EditEventRequest
    {
        public string EventId { get; set; }
        public string Title { get; set; }
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public string Location { get; set; }
        public string Contact { get; set; }
    }

    public class CreateEventRequest
    {
        public string Title { get; set; }
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public string Location { get; set; }
        public string Contact { get; set; }
    }

}
