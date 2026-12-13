using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace TranslationMap
{
    public class TranslationLink : FeatherData
    {
        public int PostId { get; set; }
        [StringLength(10)] public string Language { get; set; } = string.Empty;
        public int OriginalPostId { get; set; }
    }
}
