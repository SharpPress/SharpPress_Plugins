using System.ComponentModel.DataAnnotations;

namespace Pulse
{
    public class PulseSettings
    {
        [Display(Name = "pulse.settings.uniqueVisitors")]
        public bool CountUniqueVisitors { get; set; } = true;

        [Display(Name = "pulse.settings.keepDays")]
        public int KeepDays { get; set; } = 365;
    }
}
