using System.ComponentModel.DataAnnotations;

namespace Enamad
{
    public class EnamadSettings
    {
        [Display(Name = "enamad.settings.enabled")]
        public bool Enabled { get; set; } = true;

        [Display(Name = "enamad.settings.code")]
        [DataType(DataType.MultilineText)]
        public string Code { get; set; } = "";
    }
}
