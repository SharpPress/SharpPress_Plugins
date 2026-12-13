using System.ComponentModel.DataAnnotations;

namespace Replies
{
    public class RepliesSettings
    {
        [Display(Name = "replies.settings.hold")]
        public bool HoldForApproval { get; set; } = true;

        [Display(Name = "replies.settings.maxPerHour")]
        public int MaxPerHour { get; set; } = 5;
    }
}
