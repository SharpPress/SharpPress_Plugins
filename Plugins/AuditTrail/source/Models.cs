using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace AuditTrail
{
    public class AuditEntry : FeatherData
    {
        public DateTime At { get; set; } = DateTime.UtcNow;
        [StringLength(60)] public string Actor { get; set; } = string.Empty;
        [StringLength(40)] public string Action { get; set; } = string.Empty;
        [StringLength(200)] public string Target { get; set; } = string.Empty;
        [StringLength(500)] public string Detail { get; set; } = string.Empty;
        [StringLength(45)] public string Ip { get; set; } = string.Empty;
    }
}
