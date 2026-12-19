using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace RankRun
{
    public class RankRunSettings
    {
        [Display(Name = "rankrun.settings.apiKey", Description = "rankrun.settings.apiKeyHelp", GroupName = "rankrun.settings.groups.pufferland")]
        [DataType(DataType.Password)]
        public string ApiKey { get; set; } = string.Empty;

        [Display(Name = "rankrun.settings.apiAddress", Description = "rankrun.settings.apiAddressHelp", GroupName = "rankrun.settings.groups.pufferland")]
        public string ApiAddress { get; set; } = PufferlandClient.DefaultAddress;

        [Display(Name = "rankrun.settings.defaultServer", Description = "rankrun.settings.defaultServerHelp", GroupName = "rankrun.settings.groups.pufferland")]
        [StringLength(64)]
        public string DefaultServer { get; set; } = string.Empty;

        [Display(Name = "rankrun.settings.defaultServerName", GroupName = "rankrun.settings.groups.pufferland")]
        [StringLength(200)]
        public string DefaultServerName { get; set; } = string.Empty;
    }

    public class RankProduct : FeatherData
    {
        public int ProductId { get; set; }
        [StringLength(64)] public string Server { get; set; } = string.Empty;
        [StringLength(200)] public string ServerName { get; set; } = string.Empty;
        public string Commands { get; set; } = string.Empty;
        public string UndoCommands { get; set; } = string.Empty;
        public int Days { get; set; }
        public string ExpireCommands { get; set; } = string.Empty;
    }

    public enum DeliveryKind
    {
        Grant,
        Undo,
        Expire
    }

    public enum DeliveryStatus
    {
        Pending,
        Done,
        Failed,
        Cancelled
    }

    public class RankDelivery : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public int ProductId { get; set; }
        [StringLength(320)] public string ProductName { get; set; } = string.Empty;
        public DeliveryKind Kind { get; set; }
        [StringLength(64)] public string Player { get; set; } = string.Empty;
        [StringLength(64)] public string Server { get; set; } = string.Empty;
        public string Commands { get; set; } = string.Empty;
        public int Done { get; set; }
        public DeliveryStatus Status { get; set; }
        public int Attempts { get; set; }
        public string LastError { get; set; } = string.Empty;
        public DateTime NextAt { get; set; } = DateTime.UtcNow;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? FinishedAt { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public int Days { get; set; }
        public int Quantity { get; set; } = 1;
        public bool Closed { get; set; }

        public IReadOnlyList<string> Lines() => Commands.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
