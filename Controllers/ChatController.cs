using Microsoft.AspNetCore.Mvc;

public class ChatController : Controller
{
    [HttpGet("/Chat/{companyId}")]
    public IActionResult Index(string companyId)
    {
        ViewBag.CompanyId = companyId; // ✅ This should now work
        return View();
    }
}
