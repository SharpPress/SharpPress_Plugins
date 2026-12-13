using System.ComponentModel.DataAnnotations;

namespace AskUs
{
    public class AskUsSettings
    {
        [Display(Name = "askus.settings.notifyEmail")]
        public string NotifyEmail { get; set; } = string.Empty;

        [Display(Name = "askus.settings.maxPerHour")]
        public int MaxPerHour { get; set; } = 5;
    }
}
