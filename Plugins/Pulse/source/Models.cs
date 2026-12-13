using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace Pulse
{
    public class DailyTotal : FeatherData
    {
        [StringLength(10)] public string Day { get; set; } = string.Empty;
        public int Views { get; set; }
        public int Visitors { get; set; }
    }

    public class PathDay : FeatherData
    {
        [StringLength(10)] public string Day { get; set; } = string.Empty;
        [StringLength(300)] public string Path { get; set; } = string.Empty;
        public int Views { get; set; }
    }

    public class VisitorDay : FeatherData
    {
        [StringLength(10)] public string Day { get; set; } = string.Empty;
        [StringLength(64)] public string Hash { get; set; } = string.Empty;
    }

    public class PulseSecret : FeatherData
    {
        [StringLength(128)] public string Value { get; set; } = string.Empty;
    }
}
