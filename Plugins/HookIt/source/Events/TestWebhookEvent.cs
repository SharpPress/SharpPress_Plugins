using SharpPress.Events;

namespace HookIt.Events
{
    public class TestWebhookEvent : BaseEvent
    {
        public string TestMessage { get; } = "This is a test webhook from HookIt.";
    }
}
