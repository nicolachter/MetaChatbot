using Microsoft.AspNetCore.Mvc;

namespace MetaChatbot.Controllers
{
    public class ErrorController : Controller
    {
        [Route("Error/Error404")]
        public IActionResult Error404()
        {
            return View("Error404");
        }
    }
}
