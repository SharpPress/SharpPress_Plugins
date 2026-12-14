using System.ComponentModel.DataAnnotations;

namespace CookieConsent
{
    public class CookieConsentSettings
    {
        [Display(Name = "cookieconsent.settings.enabled")]
        public bool Enabled { get; set; } = true;

        [Display(Name = "cookieconsent.settings.message")]
        public string Message { get; set; } = "";

        [Display(Name = "cookieconsent.settings.policyUrl")]
        public string PolicyUrl { get; set; } = "";

        [Display(Name = "cookieconsent.settings.days")]
        public int RememberDays { get; set; } = 180;
    }
}
