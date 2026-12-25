using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;

namespace Bookings
{
    public sealed record Period(DateTime Start, DateTime End);

    public sealed record OpenTime(TimeOnly Opens, TimeOnly Closes);

    public sealed record DayHours(DayOfWeek Day, IReadOnlyList<OpenTime> Times);

    public static class BookingRules
    {
        public const int MaxNameLength = 100;
        public const int MaxEmailLength = 200;
        public const int MaxPhoneLength = 40;
        public const int MaxNoteLength = 2000;

        public static TimeOnly? Clock(string? value)
            => TimeOnly.TryParseExact((value ?? "").Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

        public static DateOnly? Day(string? value)
            => DateOnly.TryParseExact((value ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

        public static IReadOnlyList<DayHours> Week(IEnumerable<OpeningHour> hours, DayOfWeek first)
        {
            var all = hours.ToList();
            return Enumerable.Range(0, 7).Select(offset => (DayOfWeek)(((int)first + offset) % 7)).Select(day => new DayHours(day, all
                .Where(hour => hour.Day == (int)day)
                .Select(hour => (Opens: Clock(hour.Opens), Closes: Clock(hour.Closes)))
                .Where(hour => hour.Opens != null && hour.Closes != null && hour.Closes > hour.Opens)
                .Select(hour => new OpenTime(hour.Opens!.Value, hour.Closes!.Value))
                .OrderBy(hour => hour.Opens).ToList())).ToList();
        }

        public static bool IsOpen(IEnumerable<OpeningHour> hours, DateTime nowLocal)
        {
            var time = TimeOnly.FromDateTime(nowLocal);
            return Week(hours, nowLocal.DayOfWeek)[0].Times.Any(hour => time >= hour.Opens && time < hour.Closes);
        }

        public static bool InRange(DateOnly day, DateTime nowLocal, int maxDaysAhead)
        {
            var today = DateOnly.FromDateTime(nowLocal);
            return day >= today && day <= today.AddDays(Math.Clamp(maxDaysAhead, 1, 365));
        }

        public static IReadOnlyList<TimeOnly> Slots(
            DateOnly day,
            IEnumerable<OpeningHour> hours,
            int durationMinutes,
            int stepMinutes,
            IEnumerable<Period> taken,
            DateTime nowLocal,
            int minNoticeHours,
            int perSlot)
        {
            var duration = TimeSpan.FromMinutes(Math.Clamp(durationMinutes, 5, 24 * 60));
            var step = TimeSpan.FromMinutes(Math.Clamp(stepMinutes, 5, 24 * 60));
            var earliest = nowLocal.AddHours(Math.Max(0, minNoticeHours));
            var busy = taken.ToList();
            var capacity = Math.Max(1, perSlot);
            var result = new List<TimeOnly>();

            foreach (var hour in hours.Where(item => item.Day == (int)day.DayOfWeek))
            {
                if (Clock(hour.Opens) is not { } opens || Clock(hour.Closes) is not { } closes || closes <= opens)
                    continue;

                var start = day.ToDateTime(opens);
                var close = day.ToDateTime(closes);
                for (var slot = start; slot + duration <= close; slot += step)
                {
                    if (slot < earliest)
                        continue;
                    var end = slot + duration;
                    if (busy.Count(period => period.Start < end && slot < period.End) >= capacity)
                        continue;
                    var time = TimeOnly.FromDateTime(slot);
                    if (!result.Contains(time))
                        result.Add(time);
                }
            }

            result.Sort();
            return result;
        }

        public static IReadOnlyList<string> Validate(string name, string email, string phone, string note)
        {
            var problems = new List<string>();
            if (name.Length == 0)
                problems.Add("bookings.error.name");
            else if (name.Length > MaxNameLength)
                problems.Add("bookings.error.tooLong");
            if (!ValidEmail(email))
                problems.Add("bookings.error.email");
            if (phone.Length > MaxPhoneLength || note.Length > MaxNoteLength)
                problems.Add("bookings.error.tooLong");
            return problems;
        }

        public static bool ValidEmail(string email)
        {
            if (email.Length == 0 || email.Length > MaxEmailLength || email.Any(char.IsWhiteSpace))
                return false;
            try
            {
                return new MailAddress(email).Address == email;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static bool CanCancel(Booking booking, DateTime nowUtc)
            => booking.Status != BookingStatus.Cancelled && booking.StartsAt > nowUtc;

        public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

        public static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
