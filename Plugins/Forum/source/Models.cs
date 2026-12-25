using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace Forum
{
    public class ForumSettings
    {
        [Display(Name = "forum.settings.title", Description = "forum.settings.titleHelp")]
        [StringLength(120)]
        public string Title { get; set; } = string.Empty;

        [Display(Name = "forum.settings.rules", Description = "forum.settings.rulesHelp")]
        [DataType(DataType.MultilineText)]
        [StringLength(3000)]
        public string Rules { get; set; } = string.Empty;

        [Display(Name = "forum.settings.perPage")]
        [Range(5, 100)]
        public int PerPage { get; set; } = 20;

        [Display(Name = "forum.settings.approve", Description = "forum.settings.approveHelp")]
        [Range(0, 100)]
        public int ApproveFirst { get; set; } = 1;

        [Display(Name = "forum.settings.editMinutes", Description = "forum.settings.editMinutesHelp")]
        [Range(0, 100000)]
        public int EditMinutes { get; set; } = 60;

        [Display(Name = "forum.settings.wait", Description = "forum.settings.waitHelp")]
        [Range(0, 3600)]
        public int SecondsBetweenPosts { get; set; } = 15;

        [Display(Name = "forum.settings.mail", Description = "forum.settings.mailHelp")]
        public bool MailReplies { get; set; } = true;
    }

    public enum BoardAccess
    {
        Everyone,
        SignedIn,
        Staff
    }

    public class ForumBoard : FeatherData
    {
        [StringLength(120)] public string Name { get; set; } = string.Empty;
        [StringLength(120)] public string Slug { get; set; } = string.Empty;
        [StringLength(300)] public string Description { get; set; } = string.Empty;
        [StringLength(120)] public string Section { get; set; } = string.Empty;
        public BoardAccess Reading { get; set; } = BoardAccess.Everyone;
        public bool StaffTopics { get; set; }
        public int SortOrder { get; set; }
        public int Topics { get; set; }
        public int Posts { get; set; }
        public int LastTopicId { get; set; }
    }

    public class ForumTopic : FeatherData
    {
        public int BoardId { get; set; }
        [StringLength(160)] public string Title { get; set; } = string.Empty;
        [StringLength(96)] public string Author { get; set; } = string.Empty;
        public bool Pinned { get; set; }
        public bool Locked { get; set; }
        public bool Waiting { get; set; }
        public int Replies { get; set; }
        [StringLength(96)] public string LastAuthor { get; set; } = string.Empty;
        public DateTime LastPostAt { get; set; } = DateTime.UtcNow;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class ForumPost : FeatherData
    {
        public int TopicId { get; set; }
        [StringLength(96)] public string Author { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public bool IsFirst { get; set; }
        public bool Waiting { get; set; }
        [StringLength(96)] public string EditedBy { get; set; } = string.Empty;
        public DateTime? EditedAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class ForumReport : FeatherData
    {
        public int PostId { get; set; }
        [StringLength(96)] public string Reporter { get; set; } = string.Empty;
        [StringLength(300)] public string Reason { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class ForumMute : FeatherData
    {
        [StringLength(96)] public string Username { get; set; } = string.Empty;
        [StringLength(300)] public string Reason { get; set; } = string.Empty;
        [StringLength(96)] public string By { get; set; } = string.Empty;
        public DateTime? Until { get; set; }
    }

    public class ForumWatch : FeatherData
    {
        public int TopicId { get; set; }
        [StringLength(96)] public string Username { get; set; } = string.Empty;
        public bool Told { get; set; }
    }
}
