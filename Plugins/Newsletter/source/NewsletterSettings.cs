using System.ComponentModel.DataAnnotations;

namespace Newsletter
{
    public class NewsletterSettings
    {
        [Display(Name = "newsletter.settings.listName")]
        public string ListName { get; set; } = "Newsletter";

        [Display(Name = "newsletter.settings.doubleOptIn")]
        public bool DoubleOptIn { get; set; } = true;
    }
}
