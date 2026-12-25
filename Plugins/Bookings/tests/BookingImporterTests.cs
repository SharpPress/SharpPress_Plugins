using System.Text.Json;
using DigiShop.Tests;
using Xunit;

namespace Bookings.Tests
{
    public class BookingImporterTests
    {
        private const string Content = """
            {"services":[{"name":"Table for two","minutes":90,"price":"Free"},{"name":" "}],
             "hours":[{"day":6,"opens":"12:00","closes":"16:00"},{"day":6,"opens":"19:00","closes":"23:30"},{"day":7,"opens":"12:00","closes":"16:00"},{"day":1,"opens":"16:00","closes":"12:00"}]}
            """;

        private readonly MemoryDatabase _db = new();

        private async Task<IReadOnlyList<string>> Import(string json = Content)
        {
            using var document = JsonDocument.Parse(json);
            return await new BookingImporter(_db).ImportAsync(document.RootElement);
        }

        private async Task Fill(IEnumerable<OpeningHour> hours)
        {
            foreach (var hour in hours)
                await _db.SaveAsync(hour);
        }

        private async Task<IEnumerable<(int, string)>> Hours() => (await _db.GetAllAsync<OpeningHour>()).Select(hour => (hour.Day, hour.Opens));

        [Fact]
        public async Task ServicesAndHoursReplaceTheFirstOnesOnlyOnce()
        {
            await Fill(BookingImporter.FirstHours());

            Assert.Equal(3, (await Import()).Count);
            Assert.Equal(3, (await Import()).Count);

            var service = Assert.Single(await _db.GetAllAsync<BookingService>());
            Assert.Equal(("Table for two", 90, "Free"), (service.Name, service.DurationMinutes, service.Price));
            Assert.Equal(new[] { (6, "12:00"), (6, "19:00") }, await Hours());
        }

        [Fact]
        public async Task HoursTheOwnerChangedAreKept()
        {
            await Fill(new[] { new OpeningHour { Day = 2, Opens = "10:00", Closes = "11:00" } });
            await Import();
            Assert.Equal(new[] { (2, "10:00") }, await Hours());
        }

        [Fact]
        public async Task ContentOfAnotherShapeIsRefused() => Assert.Single(await Import("[]"));
    }
}
