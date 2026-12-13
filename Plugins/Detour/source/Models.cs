using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace Detour
{
    public class Redirect : FeatherData
    {
        [StringLength(500)] public string SourcePath { get; set; } = string.Empty;
        [StringLength(1000)] public string TargetUrl { get; set; } = string.Empty;
        public int StatusCode { get; set; } = 301;
        public int Hits { get; set; }
        public bool IsAutomatic { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? LastHitAt { get; set; }
    }

    public class PostPath : FeatherData
    {
        public int PostId { get; set; }
        [StringLength(500)] public string Path { get; set; } = string.Empty;
    }
}
