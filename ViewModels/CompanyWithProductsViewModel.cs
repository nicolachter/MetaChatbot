using MetaChatbot.Models;

namespace MetaChatbot.ViewModels
{
    public class CompanyWithProductsViewModel
    {
        public Company Company { get; set; }
        public List<Product> Products { get; set; }
    }
}
