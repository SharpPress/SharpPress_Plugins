using System.ComponentModel.DataAnnotations;

namespace AuditTrail
{
    public class AuditSettings
    {
        [Display(Name = "audit.settings.retention")]
        public int RetentionDays { get; set; } = 90;
    }
}
