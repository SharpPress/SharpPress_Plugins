using System.ComponentModel.DataAnnotations;

namespace TranslationMap
{
    public class TranslationSettings
    {
        [Display(Name = "translations.settings.pattern")]
        public string PostPattern { get; set; } = string.Empty;
    }
}
