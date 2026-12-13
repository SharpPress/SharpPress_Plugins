using System.ComponentModel.DataAnnotations;

namespace ReadingTime
{
    public class ReadingTimeSettings
    {
        [Display(Name = "readingtime.settings.showTime")]
        public bool ShowReadingTime { get; set; } = true;

        [Display(Name = "readingtime.settings.showToc")]
        public bool ShowContents { get; set; } = true;

        [Display(Name = "readingtime.settings.minHeadings")]
        public int MinHeadings { get; set; } = 3;

        [Display(Name = "readingtime.settings.wordsPerMinute")]
        public int WordsPerMinute { get; set; } = 200;
    }
}
