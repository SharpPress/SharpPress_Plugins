using System.ComponentModel.DataAnnotations;

namespace ImageOptimizer
{
    public class ImageOptimizerSettings
    {
        [Display(Name = "imageoptimizer.settings.enabled")]
        public bool Enabled { get; set; } = true;

        [Display(Name = "imageoptimizer.settings.convert")]
        public bool ConvertToWebp { get; set; } = true;

        [Display(Name = "imageoptimizer.settings.quality")]
        public int Quality { get; set; } = 82;

        [Display(Name = "imageoptimizer.settings.maxDimension")]
        public int MaxDimension { get; set; } = 2560;

        [Display(Name = "imageoptimizer.settings.lazy")]
        public bool AddLazyLoading { get; set; } = true;
    }
}
