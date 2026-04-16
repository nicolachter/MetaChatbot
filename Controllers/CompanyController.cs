using Microsoft.AspNetCore.Mvc;
using MetaChatbot.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using System.Globalization;
using MetaChatbot.ViewModels;
using MetaChatbot.Models;
using Vosk;
using System.Linq;

namespace MetaChatbot.Controllers
{
    public class CompanyController : Controller
    {
        private readonly MongoDbService _mongoDbService;

        public CompanyController(MongoDbService mongoDbService)
        {
            _mongoDbService = mongoDbService;
        }

        [HttpGet("/dashboard")]
        public async Task<IActionResult> Dashboard()
        {
            string companyId = User.FindFirst("CompanyId")?.Value;
            if (string.IsNullOrEmpty(companyId))
                return Unauthorized();

            var lastAccessStr = HttpContext.Session.GetString("LastDashboardAccess");
            if (!string.IsNullOrEmpty(lastAccessStr) &&
                DateTime.TryParse(lastAccessStr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var lastAccess))
            {
                if ((DateTime.UtcNow - lastAccess).TotalMinutes > 5)
                {
                    HttpContext.Session.Clear();
                    await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return RedirectToAction("Login", "Auth");
                }
            }

            HttpContext.Session.SetString("LastDashboardAccess", DateTime.UtcNow.ToString("o"));

            var company = await _mongoDbService.GetCompanyByIdAsync(companyId);
            if (company == null)
                return NotFound();

            return View(company);
        }

        [HttpGet("/products")]
        public async Task<IActionResult> CompanyProducts()
        {
            string companyId = User.FindFirst("CompanyId")?.Value;
            if (string.IsNullOrEmpty(companyId))
                return Unauthorized();

            var lastAccessStr = HttpContext.Session.GetString("LastDashboardAccess");
            if (!string.IsNullOrEmpty(lastAccessStr) &&
                DateTime.TryParse(lastAccessStr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var lastAccess))
            {
                if ((DateTime.UtcNow - lastAccess).TotalMinutes > 5)
                {
                    HttpContext.Session.Clear();
                    await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return RedirectToAction("Login", "Auth");
                }
            }

            HttpContext.Session.SetString("LastDashboardAccess", DateTime.UtcNow.ToString("o"));

            var company = await _mongoDbService.GetCompanyByIdAsync(companyId);
            if (company == null)
                return NotFound();

            var products = await _mongoDbService.GetProductsByCompanyIdAsync(companyId);
            products = products.OrderByDescending(p => p.CreatedOn).ToList();

            var model = new CompanyWithProductsViewModel
            {
                Company = company,
                Products = products
            };

            return View("CompanyProducts", model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddProduct(Product product)
        {
            var errors = ValidateProduct(product);
            if (errors.Any())
            {
                return BadRequest(new { message = "Invalid product data.", errors });
            }

            product.Id = null;
            product.CreatedOn = DateTime.UtcNow;
            product.Price = double.Parse(product.Price, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

            var company = await _mongoDbService.GetCompanyByIdAsync(product.CompanyId);
            if (company == null)
                return NotFound("Company not found.");

            await _mongoDbService.AddProductAsync(product);
            TempData["SuccessMessage"] = "Product added successfully.";
            return RedirectToAction("CompanyProducts");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateProduct(Product ProductToUpdate)
        {
            if (string.IsNullOrEmpty(ProductToUpdate.Id))
                return RedirectToAction("CompanyProducts");

            var existing = await _mongoDbService.FindAsync(ProductToUpdate.Id);
            if (existing == null || existing.CompanyId != ProductToUpdate.CompanyId)
                return NotFound();

            var errors = ValidateProduct(ProductToUpdate);
            if (errors.Any())
            {
                return BadRequest(new { message = "Invalid product data.", errors });
            }

            existing.Name = ProductToUpdate.Name;
            existing.Description = ProductToUpdate.Description;
            existing.Price = double.Parse(ProductToUpdate.Price, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            existing.Category = ProductToUpdate.Category;
            existing.SubCategory = ProductToUpdate.SubCategory;
            existing.Link = string.IsNullOrWhiteSpace(ProductToUpdate.Link) ? null : ProductToUpdate.Link.Trim();

            await _mongoDbService.UpdateAsync(existing);
            TempData["SuccessMessage"] = "Product updated successfully.";
            return RedirectToAction("CompanyProducts");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteProduct(string Id, string CompanyId)
        {
            if (string.IsNullOrEmpty(Id) || string.IsNullOrEmpty(CompanyId))
            {
                return RedirectToAction("CompanyProducts");
            }

            var product = await _mongoDbService.FindAsync(Id);
            if (product == null || product.CompanyId != CompanyId)
            {
                return NotFound();
            }

            await _mongoDbService.DeleteAsync(Id);
            TempData["SuccessMessage"] = "Product removed successfully.";
            return RedirectToAction("CompanyProducts");
        }

        // Shared validation method
        private List<string> ValidateProduct(Product product)
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(product.Name))
                errors.Add("Name is required.");
            if (string.IsNullOrWhiteSpace(product.Description))
                errors.Add("Description is required.");
            if (string.IsNullOrWhiteSpace(product.Category))
                errors.Add("Category is required.");
            if (string.IsNullOrWhiteSpace(product.SubCategory))
                errors.Add("Sub-Category is required.");

            if (string.IsNullOrWhiteSpace(product.Price) ||
                !double.TryParse(product.Price, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
            {
                errors.Add("Price must be a valid number.");
            }

            if (!string.IsNullOrWhiteSpace(product.Link))
            {
                if (!Uri.TryCreate(product.Link, UriKind.Absolute, out var uriResult) ||
                    (uriResult.Scheme != Uri.UriSchemeHttp && uriResult.Scheme != Uri.UriSchemeHttps))
                {
                    errors.Add("Invalid URL format.");
                }
            }

            return errors;
        }
    }
}
