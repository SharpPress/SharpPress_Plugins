using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace Newsletter
{
    public class Subscriber : FeatherData
    {
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        [StringLength(64)] public string Token { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ConfirmedAt { get; set; }
    }
}
