using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace LinkWatch
{
    public class LinkCheck : FeatherData
    {
        [StringLength(500)] public string Url { get; set; } = string.Empty;
        public int PostId { get; set; }
        [StringLength(255)] public string PostTitle { get; set; } = string.Empty;
        public int StatusCode { get; set; }
        [StringLength(300)] public string Error { get; set; } = string.Empty;
        public bool Broken { get; set; }
        public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
    }
}
