using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace Replies
{
    public enum CommentStatus
    {
        Pending = 0,
        Approved = 1,
        Spam = 2
    }

    public class Comment : FeatherData
    {
        public int PostId { get; set; }
        public int ParentId { get; set; }
        [StringLength(100)] public string AuthorName { get; set; } = string.Empty;
        [StringLength(200)] public string AuthorEmail { get; set; } = string.Empty;
        [StringLength(60)] public string UserName { get; set; } = string.Empty;
        [StringLength(2000)] public string Body { get; set; } = string.Empty;
        public CommentStatus Status { get; set; } = CommentStatus.Pending;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
