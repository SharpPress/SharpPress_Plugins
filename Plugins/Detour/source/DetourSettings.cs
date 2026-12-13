using System.ComponentModel.DataAnnotations;

namespace Detour
{
    public class DetourSettings
    {
        [Display(Name = "detour.settings.pattern")]
        public string PostPattern { get; set; } = string.Empty;

        [Display(Name = "detour.settings.autoRedirect")]
        public bool AutoRedirect { get; set; } = true;
    }
}
