using System.ComponentModel.DataAnnotations;

namespace Bookings
{
    public class BookingSettings
    {
        [Display(Name = "bookings.settings.notifyEmail")]
        public string NotifyEmail { get; set; } = "";

        [Display(Name = "bookings.settings.autoConfirm")]
        public bool AutoConfirm { get; set; } = true;

        [Display(Name = "bookings.settings.stepMinutes")]
        public int StepMinutes { get; set; } = 30;

        [Display(Name = "bookings.settings.minNoticeHours")]
        public int MinNoticeHours { get; set; } = 2;

        [Display(Name = "bookings.settings.maxDaysAhead")]
        public int MaxDaysAhead { get; set; } = 60;

        [Display(Name = "bookings.settings.perSlot")]
        public int PerSlot { get; set; } = 1;
    }
}
