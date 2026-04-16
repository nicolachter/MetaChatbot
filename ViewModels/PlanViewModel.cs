namespace MetaChatbot.ViewModels
{
    public class PlanViewModel
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public int Messages { get; set; }
        public decimal Price { get; set; }
    }

    public class PricingModel
    {
        public PlanViewModel Basic { get; set; }
        public PlanViewModel Standard { get; set; }
        public PlanViewModel Premium { get; set; }
    }
}
