using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace Bookings
{
    public enum BookingStatus
    {
        Pending,
        Confirmed,
        Cancelled
    }

    public class BookingService : FeatherData
    {
        [StringLength(120)] public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int DurationMinutes { get; set; } = 60;
        [StringLength(60)] public string Price { get; set; } = "";
        public bool IsActive { get; set; } = true;
        public int SortOrder { get; set; }
    }

    public class OpeningHour : FeatherData
    {
        public int Day { get; set; }
        [StringLength(5)] public string Opens { get; set; } = "09:00";
        [StringLength(5)] public string Closes { get; set; } = "17:00";
    }

    public class Booking : FeatherData
    {
        public int ServiceId { get; set; }
        [StringLength(120)] public string ServiceName { get; set; } = "";
        public DateTime StartsAt { get; set; }
        public DateTime EndsAt { get; set; }
        [StringLength(100)] public string Name { get; set; } = "";
        [StringLength(200)] public string Email { get; set; } = "";
        [StringLength(40)] public string Phone { get; set; } = "";
        public string Note { get; set; } = "";
        public BookingStatus Status { get; set; } = BookingStatus.Pending;
        [StringLength(64)] public string Token { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
