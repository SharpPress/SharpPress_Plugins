using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace BackupKeeper
{
    public class BackupRun : FeatherData
    {
        public DateTime RunAt { get; set; } = DateTime.UtcNow;
        public bool Succeeded { get; set; }
        [StringLength(120)] public string FileName { get; set; } = string.Empty;
        public long Bytes { get; set; }
        [StringLength(1000)] public string Message { get; set; } = string.Empty;
        public bool Automatic { get; set; }
    }
}
