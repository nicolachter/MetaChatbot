using Microsoft.AspNetCore.Mvc;
using MetaChatbot.ViewModels;
using System.Net;
using MetaChatbot.Services;
using System.Net.Mail;

namespace MetaChatbot.Controllers
{
    public class HomeController : Controller
    {
        [HttpGet("/")]
        public IActionResult Index()
        {
            return View(); // Looks for Views/Home/Index.cshtml by convention
        }

        [HttpGet("/googlee9932f9540bd69ce.html")]
        public IActionResult GoogleVerification()
        {
            var filePath = Path.Combine(Directory.GetCurrentDirectory(), "views", "home", "googlee9932f9540bd69ce.html");
            return PhysicalFile(filePath, "text/html");
        }

        [HttpGet("/about")]
        public IActionResult About() => View(); // This will look for Views/Home/About.cshtml

        [HttpGet("/contact")]
        public IActionResult Contact() => View();

        [HttpGet("/faq")]
        public IActionResult Faq() => View();
        [HttpGet("/TermOfService")]
        public IActionResult TermOfService() => View();
        [HttpGet("/Privacy")]
        public IActionResult Privacy() => View();

        




        [HttpPost("/contact")]
        public IActionResult Contact(ContactFormModel model)
        {
            if (!ModelState.IsValid)
            {
                foreach (var key in ModelState.Keys)
                {
                    var errors = ModelState[key].Errors;
                    foreach (var error in errors)
                    {
                        Console.WriteLine($"Field: {key}, Error: {error.ErrorMessage}");
                    }
                }
                return View(model);
            }

            try
            {
                var fromAddress = new MailAddress("lachtersolutions@gmail.com", "Lachter-Software Website");
                var toAddress = new MailAddress("lachtersolutions@gmail.com"); // Where you want to receive contact messages
                string fromPassword = "qgsxkagvivdutcvu"; // The 16-char app password from Gmail
                string subject = $"Contact form message from {model.Name}";
                string body = $"Name: {model.Name}\nEmail: {model.Email}\nMessage:\n{model.Message}";

                var smtp = new SmtpClient
                {
                    Host = "smtp.gmail.com",
                    Port = 587,
                    EnableSsl = true,
                    DeliveryMethod = SmtpDeliveryMethod.Network,
                    UseDefaultCredentials = false,
                    Credentials = new NetworkCredential(fromAddress.Address, fromPassword)
                };

                using (var message = new MailMessage(fromAddress, toAddress)
                {
                    Subject = subject,
                    Body = body
                })
                {
                    smtp.Send(message);
                }

                TempData["Success"] = "Thank you! We’ll be in touch shortly.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Sorry, something went wrong sending your message.";
                // optionally log the exception ex.Message somewhere
            }

            return RedirectToAction("Contact");
        }

        [HttpGet("/features")]
        public IActionResult Features() => View();


        [HttpGet("/pricing")]
        public IActionResult Pricing()
        {
            var model = new PricingModel
            {
                Basic = new PlanViewModel
                {
                    Name = "Basic",
                    Description = "For small businesses and early adopters.",
                    Messages = 1500,
                    Price = 158
                },
                Standard = new PlanViewModel
                {
                    Name = "Standard",
                    Description = "For growing brands and active campaigns.",
                    Messages = 5000,
                    Price = 528
                },
                Premium = new PlanViewModel
                {
                    Name = "Premium",
                    Description = "For high-volume businesses and agencies.",
                    Messages = 10000,
                    Price = 1056
                }
            };

            return View(model);
        }

        [HttpGet("/integrations")]
        public IActionResult Integrations() => View();



    }
}
