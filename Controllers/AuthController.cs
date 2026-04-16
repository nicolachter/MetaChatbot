using Microsoft.AspNetCore.Mvc;
using MetaChatbot.Services;
using MetaChatbot.ViewModels;
using MetaChatbot.Models;
using MongoDB.Bson;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using MongoDB.Driver;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MetaChatbot.Controllers
{
    public class AuthController : Controller
    {
        private readonly MongoDbService _mongo;
        private readonly IMemoryCache _cache;

        public AuthController(MongoDbService mongo, IMemoryCache cache)
        {
            _mongo = mongo;
            _cache = cache;
        }

        [HttpGet("/login")]
        public IActionResult Login() => View();

        [HttpPost("/login")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                foreach (var key in ModelState.Keys)
                {
                    foreach (var error in ModelState[key].Errors)
                    {
                        Console.WriteLine($"Validation error on {key}: {error.ErrorMessage}");
                    }
                }
                return View(model);
            }

            var hashedPassword = HashPassword(model.Password);
            var company = await _mongo.GetCompanyByEmailAndPasswordAsync(model.Email, hashedPassword);


            if (company == null)
            {
                ModelState.AddModelError("", "Invalid email or password.");
                return View(model);
            }

            // Create claims
            var claims = new List<Claim>
    {
        new Claim(ClaimTypes.Name, company.CompanyName),
        new Claim("CompanyId", company.CompanyId.ToString()), // Save CompanyId
        new Claim(ClaimTypes.Email, company.Email)
    };

            //  Create identity and principal
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);

            //  Sign in
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);

            //  Redirect to Company Dashboard
            return RedirectToAction("Dashboard", "Company");
        }


        [HttpGet("/register")]
        public IActionResult Register() => View();

        [HttpPost("/register")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
            var cacheKey = $"register:{ipAddress}";

            var fullPhoneNumber = model.CountryCode.Trim() + model.PhoneNumber.Trim().Replace(" ", "").Replace("-", "");

            var attemptCount = _cache.GetOrCreate(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2);
                return 0;
            });

            if (attemptCount >= 5)
            {
                TempData["RateLimitMessage"] = "Too many attempts. Try again in 2 minutes.";
                return RedirectToAction("Register", "Auth");
            }

            _cache.Set(cacheKey, attemptCount + 1, TimeSpan.FromMinutes(2));

            // Check if company name already exists
            if (await _mongo.CompanyExistsAsync(model.CompanyName))
            {
                ModelState.AddModelError(nameof(model.CompanyName), "A company with that name is already registered.");
                return View(model);
            }

            // 🔐 Check if email is already taken
            if (await _mongo.IsEmailTakenAsync(model.Email))
            {
                ModelState.AddModelError(nameof(model.Email), "An account with that email already exists.");
                return View(model);
            }


            try
            {
                DateTime time = DateTime.UtcNow;
                var newCompany = new Company
                {
                    CompanyId = ObjectId.GenerateNewId(),
                    Email = model.Email,
                    Password = HashPassword(model.Password),
                    CompanyName = model.CompanyName,
                    PhoneNumber = fullPhoneNumber,
                    CreatedOn = time,
                    LastUpdate = time,
                    IsActive = false
                };

                await _mongo.InsertCompanyAsync(newCompany);
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", $"Error saving user: {ex.Message}");
                return View(model);
            }

            // Set a TempData flag/message to show on next page load
            TempData["RegistrationSuccessMessage"] = "Thanks for registering, a salesperson will contact you for an appointment.";


            return RedirectToAction("Login");
        }


        [HttpGet("/logout")]
        public async Task<IActionResult> Logout()
        {
            var referer = Request.Headers["Referer"].ToString(); // Get the page the user came from
            var isDashboard = referer.Contains("/dashboard", StringComparison.OrdinalIgnoreCase);

            HttpContext.Session.Clear(); // Clear session
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            if (isDashboard)
            {
                // If on dashboard, send to login
                return RedirectToAction("Login", "Auth");
            }
            else if (!string.IsNullOrEmpty(referer))
            {
                // If logged out from other pages, go back
                return Redirect(referer);
            }

            // Fallback
            return RedirectToAction("Index", "Home");
        }





        private static string HashPassword(string password)
        {
            using var sha256 = SHA256.Create();
            var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(password));
            return Convert.ToBase64String(bytes);
        }
    }
}
