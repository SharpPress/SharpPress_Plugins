using System.ComponentModel.DataAnnotations;

namespace Maintenance
{
    public class MaintenanceSettings
    {
        [Display(Name = "maintenance.settings.enabled")]
        public bool Enabled { get; set; } = false;

        [Display(Name = "maintenance.settings.serviceUnavailable")]
        public bool SendServiceUnavailable { get; set; } = true;

        [Display(Name = "maintenance.settings.pageTitle")]
        public string PageTitle { get; set; } = "";

        [Display(Name = "maintenance.settings.message")]
        public string Message { get; set; } = "";

        [Display(Name = "maintenance.settings.expectedBack")]
        public string ExpectedBack { get; set; } = "";

        [Display(Name = "maintenance.settings.allowedIps")]
        public string AllowedIps { get; set; } = "";
    }
}
