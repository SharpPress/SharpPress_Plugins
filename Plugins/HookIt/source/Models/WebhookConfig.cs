using SharpPress.Models;

namespace HookIt.Models
{
    public class WebhookConfig : FeatherData
    {
        public string EventTypeName { get; set; } = "";
        public string Url { get; set; } = "";
        public string? Secret { get; set; }
        public string? ContentType { get; set; } = "application/json";
        public bool IsEnabled { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? LastError { get; set; }
    }

    public class WebhookDeliveryLog : FeatherData
    {
        public int WebhookId { get; set; }
        public string EventTypeName { get; set; } = "";
        public string Url { get; set; } = "";
        public int StatusCode { get; set; }
        public string? ResponseBody { get; set; }
        public long DurationMs { get; set; }
        public string? ErrorMessage { get; set; }
        public DateTime SentAt { get; set; } = DateTime.UtcNow;
    }
}