using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace AskUs
{
    public class ContactMessage : FeatherData
    {
        [StringLength(100)] public string Name { get; set; } = string.Empty;
        [StringLength(200)] public string Email { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public bool IsRead { get; set; }
    }
}
