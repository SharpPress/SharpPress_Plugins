using System.ComponentModel.DataAnnotations;

namespace LinkWatch
{
    public class LinkWatchSettings
    {
        [Display(Name = "linkwatch.settings.timeout")]
        public int TimeoutSeconds { get; set; } = 10;

        [Display(Name = "linkwatch.settings.parallel")]
        public int Parallel { get; set; } = 4;
    }
}
