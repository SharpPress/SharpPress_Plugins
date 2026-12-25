using System.Globalization;
using SharpPress.Localization;
using Xunit;

namespace Bookings.Tests
{
    public class BookingRulesTests
    {
        private sealed class KeyText : ITranslator
        {
            public string this[string key] => key;
            public string Get(string key, object? args = null) => key;
            public string Plural(string key, long count, object? args = null) => key;
            public bool Has(string key) => true;
            public CultureInfo Culture => CultureInfo.InvariantCulture;
            public bool IsRightToLeft => false;
        }

        private static readonly DateOnly Monday = new(2026, 12, 21);
        private static readonly OpeningHour[] Hours = { new() { Day = 1, Opens = "09:00", Closes = "12:00" }, new() { Day = 1, Opens = "13:00", Closes = "14:00" } };
        private static readonly DateTime EarlierNow = new(2026, 12, 20, 8, 0, 0);

        private static IReadOnlyList<string> Times(IReadOnlyList<TimeOnly> slots) => slots.Select(slot => slot.ToString("HH:mm")).ToList();

        [Fact]
        public void SlotsFollowTheOpeningHoursAndLength()
            => Assert.Equal(new[] { "09:00", "09:30", "10:00", "10:30", "11:00", "13:00" },
                Times(BookingRules.Slots(Monday, Hours, 60, 30, Array.Empty<Period>(), EarlierNow, 2, 1)));

        [Fact]
        public void TheWeekStartsOnTheChosenDayAndKnowsWhenItIsOpen()
        {
            var week = BookingRules.Week(Hours, DayOfWeek.Saturday);
            Assert.Equal(new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday }, week.Take(3).Select(day => day.Day));
            Assert.Equal(7, week.Count);
            Assert.Equal(2, week[2].Times.Count);
            Assert.Empty(week[0].Times);

            Assert.True(BookingRules.IsOpen(Hours, Monday.ToDateTime(new TimeOnly(9, 0))));
            Assert.False(BookingRules.IsOpen(Hours, Monday.ToDateTime(new TimeOnly(12, 0))));
            Assert.False(BookingRules.IsOpen(Hours, Monday.AddDays(1).ToDateTime(new TimeOnly(9, 30))));
        }

        [Fact]
        public void ShownTimesAreNotShiftedTwice()
        {
            var zone = SiteTime.Zone;
            try
            {
                SiteTime.Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromMinutes(210), "test", "test");
                Assert.Equal("09:00", BookingEndpoints.LocalDate(new KeyText(), Monday.ToDateTime(new TimeOnly(9, 0)), "HH:mm"));
            }
            finally
            {
                SiteTime.Zone = zone;
            }
        }

        [Fact]
        public void ClosedDaysAndBadHoursGiveNoSlots()
        {
            Assert.Empty(BookingRules.Slots(Monday.AddDays(1), Hours, 30, 30, Array.Empty<Period>(), EarlierNow, 0, 1));
            Assert.Empty(BookingRules.Slots(Monday, new[] { new OpeningHour { Day = 1, Opens = "12:00", Closes = "09:00" }, new OpeningHour { Day = 1, Opens = "x", Closes = "10:00" } }, 30, 30, Array.Empty<Period>(), EarlierNow, 0, 1));
        }

        [Fact]
        public void TakenTimesAndNoticeAreLeftOut()
        {
            var taken = new[] { new Period(Monday.ToDateTime(new TimeOnly(10, 0)), Monday.ToDateTime(new TimeOnly(11, 0))) };
            var now = Monday.ToDateTime(new TimeOnly(7, 30));

            Assert.Equal(new[] { "11:00", "13:00" }, Times(BookingRules.Slots(Monday, Hours, 60, 30, taken, now, 2, 1)));
            Assert.Contains("10:00", Times(BookingRules.Slots(Monday, Hours, 60, 30, taken, now, 2, 2)));
        }

        [Fact]
        public void TextIsParsedStrictly()
        {
            Assert.Equal(new TimeOnly(9, 5), BookingRules.Clock(" 09:05 "));
            Assert.Null(BookingRules.Clock("9am"));
            Assert.Equal(Monday, BookingRules.Day("2026-12-21"));
            Assert.Null(BookingRules.Day("21/12/2026"));
        }

        [Fact]
        public void TheBookingWindowIsChecked()
        {
            var now = new DateTime(2026, 12, 21, 10, 0, 0);

            Assert.True(BookingRules.InRange(Monday, now, 30));
            Assert.False(BookingRules.InRange(Monday.AddDays(-1), now, 30));
            Assert.False(BookingRules.InRange(Monday.AddDays(31), now, 30));
        }

        [Fact]
        public void DetailsAreValidated()
        {
            Assert.Empty(BookingRules.Validate("Sara", "sara@site.test", "", ""));
            Assert.Equal(new[] { "bookings.error.name", "bookings.error.email" }, BookingRules.Validate("", "nope", "", ""));
            Assert.Contains("bookings.error.tooLong", BookingRules.Validate(new string('a', 101), "a@b.test", "", ""));
            Assert.Contains("bookings.error.tooLong", BookingRules.Validate("A", "a@b.test", new string('1', 41), ""));
            Assert.False(BookingRules.ValidEmail("a b@c.test"));
            Assert.False(BookingRules.ValidEmail("Name <a@b.test>"));
        }

        [Fact]
        public void OnlyFutureLiveBookingsCanBeCancelled()
        {
            var now = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);

            Assert.True(BookingRules.CanCancel(new Booking { StartsAt = now.AddHours(1) }, now));
            Assert.False(BookingRules.CanCancel(new Booking { StartsAt = now.AddHours(-1) }, now));
            Assert.False(BookingRules.CanCancel(new Booking { StartsAt = now.AddHours(1), Status = BookingStatus.Cancelled }, now));
        }

        [Fact]
        public void TokensAreLongAndOneLineTextHasNoBreaks()
        {
            Assert.Equal(32, BookingRules.NewToken().Length);
            Assert.NotEqual(BookingRules.NewToken(), BookingRules.NewToken());
            Assert.Equal("a  b", BookingRules.OneLine(" a\r\nb "));
        }
    }
}
