using System.Security.Cryptography;
using SharpPress.Plugins;

namespace Newsletter
{
    public enum SubscribeOutcome
    {
        Invalid,
        ConfirmationNeeded,
        Subscribed
    }

    public sealed record SubscribeResult(SubscribeOutcome Outcome, string Email, string Token);

    public sealed class SubscriptionService
    {
        private readonly IPluginDatabase _db;
        private readonly Func<DateTime> _clock;

        public SubscriptionService(IPluginDatabase db, Func<DateTime> clock)
        {
            _db = db;
            _clock = clock;
        }

        public const int MaxEmailLength = 200;

        public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

        public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Length > MaxEmailLength || email.Any(char.IsWhiteSpace))
                return false;

            var at = email.IndexOf('@');
            if (at <= 0 || email.IndexOf('@', at + 1) >= 0)
                return false;

            var domain = email[(at + 1)..];
            return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
        }

        public async Task<SubscribeResult> RequestAsync(string? rawEmail, bool doubleOptIn)
        {
            var email = Normalize(rawEmail);
            if (!IsValidEmail(email))
                return new SubscribeResult(SubscribeOutcome.Invalid, email, string.Empty);

            var subscriber = await _db.FindAsync<Subscriber>(item => item.Email == email);
            if (subscriber == null)
            {
                subscriber = new Subscriber { Email = email, CreatedAt = _clock() };
            }
            else if (subscriber.ConfirmedAt != null)
            {
                return new SubscribeResult(SubscribeOutcome.ConfirmationNeeded, email, string.Empty);
            }

            subscriber.Token = NewToken();
            if (doubleOptIn)
            {
                subscriber.ConfirmedAt = null;
                await _db.SaveAsync(subscriber);
                return new SubscribeResult(SubscribeOutcome.ConfirmationNeeded, email, subscriber.Token);
            }

            subscriber.ConfirmedAt = _clock();
            await _db.SaveAsync(subscriber);
            return new SubscribeResult(SubscribeOutcome.Subscribed, email, subscriber.Token);
        }

        public async Task<Subscriber?> ConfirmAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var subscriber = await _db.FindAsync<Subscriber>(item => item.Token == token);
            if (subscriber == null)
                return null;

            if (subscriber.ConfirmedAt == null)
            {
                subscriber.ConfirmedAt = _clock();
                await _db.SaveAsync(subscriber);
            }

            return subscriber;
        }

        public async Task<bool> RemoveByTokenAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return false;

            var subscriber = await _db.FindAsync<Subscriber>(item => item.Token == token);
            if (subscriber == null)
                return false;

            await _db.DeleteAsync<Subscriber>(subscriber.Id);
            return true;
        }
    }
}
