using System.ComponentModel.DataAnnotations;

namespace MetaChatbot.ViewModels
{
    public class ContactFormModel
    {
        //[Required(ErrorMessage = "Name is required")]
        public string Name { get; set; }

        //[Required(ErrorMessage = "Email is required")]
        //[EmailAddress(ErrorMessage = "Invalid email address")]
        public string Email { get; set; }

        public string PhoneNumber { get; set; }

        //[Required(ErrorMessage = "Message is required")]
        public string Message { get; set; }
    }

}
