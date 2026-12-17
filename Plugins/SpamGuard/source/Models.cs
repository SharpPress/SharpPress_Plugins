using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace SpamGuard
{
    public class BlockedAttempt : FeatherData
    {
        [StringLength(200)]
        public string Path { get; set; } = "";

        [StringLength(40)]
        public string Reason { get; set; } = "";

        public DateTime At { get; set; } = DateTime.UtcNow;
    }
}
