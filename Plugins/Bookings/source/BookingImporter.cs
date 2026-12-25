using System.Text.Json;
using SharpPress.Plugins;

namespace Bookings
{
    public sealed class BookingImporter
    {
        private readonly IPluginDatabase _db;

        public BookingImporter(IPluginDatabase db) => _db = db;

        public static IReadOnlyList<OpeningHour> FirstHours()
            => Enumerable.Range(1, 5).Select(day => new OpeningHour { Day = day, Opens = "09:00", Closes = "17:00" }).ToList();

        public static bool Untouched(IEnumerable<OpeningHour> hours)
            => hours.Select(hour => (hour.Day, hour.Opens, hour.Closes)).Order().SequenceEqual(FirstHours().Select(hour => (hour.Day, hour.Opens, hour.Closes)));

        public async Task<IReadOnlyList<string>> ImportAsync(JsonElement data)
        {
            if (data.ValueKind != JsonValueKind.Object)
                return new[] { "The starter content must be an object." };

            var problems = new List<string>();
            var known = (await _db.GetAllAsync<BookingService>()).Select(service => service.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var order = known.Count;
            foreach (var item in Items(data, "services"))
            {
                var name = Text(item, "name", 120);
                if (name.Length == 0)
                    problems.Add("A service has no name.");
                else if (known.Add(name))
                    await _db.SaveAsync(new BookingService
                    {
                        Name = name,
                        Description = Text(item, "description", 2000),
                        DurationMinutes = Math.Clamp(Whole(item, "minutes", 60), 5, 24 * 60),
                        Price = Text(item, "price", 60),
                        SortOrder = order++
                    });
            }

            var hours = new List<OpeningHour>();
            foreach (var item in Items(data, "hours"))
            {
                var hour = new OpeningHour { Day = Whole(item, "day", -1), Opens = Text(item, "opens", 5), Closes = Text(item, "closes", 5) };
                if (hour.Day is < 0 or > 6 || BookingRules.Clock(hour.Opens) is not { } opens || BookingRules.Clock(hour.Closes) is not { } closes || closes <= opens)
                    problems.Add($"These opening hours are not valid: day {hour.Day}, {hour.Opens} to {hour.Closes}.");
                else
                    hours.Add(hour);
            }

            var current = await _db.GetAllAsync<OpeningHour>();
            if (hours.Count == 0 || (current.Count > 0 && !Untouched(current)))
                return problems;
            foreach (var old in current)
                await _db.DeleteAsync<OpeningHour>(old.Id);
            foreach (var hour in hours)
                await _db.SaveAsync(hour);
            return problems;
        }

        private static IEnumerable<JsonElement> Items(JsonElement data, string name)
            => data.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).ToList() : new List<JsonElement>();

        private static string Text(JsonElement item, string name, int max)
        {
            var text = item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : string.Empty;
            return text.Length > max ? text[..max] : text;
        }

        private static int Whole(JsonElement item, string name, int fallback)
            => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : fallback;
    }
}
