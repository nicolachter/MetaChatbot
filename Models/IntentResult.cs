namespace MetaChatbot.Models
{
    public class IntentResult
    {
        public string is_product_query { get; set; } = "no";
        public string is_human_request { get; set; } = "no";
        public string is_customer_service_request { get; set; } = "no";
        public string is_appointment_request { get; set; } = "no";


        public bool IsProductQuery => is_product_query?.ToLower() == "yes";
        public bool IsHumanRequest => is_human_request?.ToLower() == "yes";
        public bool IsCustomerServiceRequest => is_customer_service_request?.ToLower() == "yes";
        public bool IsAppointmentRequest => is_appointment_request?.ToLower() == "yes";
    }
}
