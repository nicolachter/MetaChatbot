using System.ComponentModel.DataAnnotations;

namespace MetaChatbot.ViewModels
{
    public class RegisterViewModel
    {
        [Required(ErrorMessage = "Company name is required")]
        public string CompanyName { get; set; }

        [Required(ErrorMessage = "Email is required")]
        [RegularExpression(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", ErrorMessage = "Invalid email address")]
        public string Email { get; set; }

        [Required(ErrorMessage = "Country code is required")]
        public string CountryCode { get; set; }

        [Required(ErrorMessage = "Phone number is required")]
        [RegularExpression(@"^(0\d{9}|\d{9})$", ErrorMessage = "Phone number must be 9 digits or 10 digits starting with 0")]
        public string PhoneNumber { get; set; }


        [Required(ErrorMessage = "Password is required")]
        [DataType(DataType.Password)]
        public string Password { get; set; }

        [Required(ErrorMessage = "Confirm password is required")]
        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "Passwords do not match")]
        public string ConfirmPassword { get; set; }
    }
}
