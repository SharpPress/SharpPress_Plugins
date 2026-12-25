using System.Net;
using SharpPress.Localization;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]

namespace Bookings
{
    public class BookingsPlugin : IPlugin
    {
        private const string CalendarIcon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><rect x=\"3\" y=\"5\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M16 3v4M8 3v4M3 10h18\"/><path d=\"M9 15l2 2 4-4\"/></svg>";

        public static IPluginContext? Context { get; private set; }

        public string Name => "Bookings";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(BookingsPlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "bookings.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            var db = context.Database;
            await db.MigrateAsync(1, async () =>
            {
                await db.CreateTableAsync<BookingService>();
                await db.CreateTableAsync<OpeningHour>();
                await db.CreateTableAsync<Booking>();
                foreach (var hour in BookingImporter.FirstHours())
                    await db.SaveAsync(hour);
            });
            await db.MigrateAsync(2, async () =>
            {
                await db.CreateIndexAsync<Booking>(nameof(Booking.StartsAt));
                await db.CreateIndexAsync<Booking>(nameof(Booking.Token));
            });

            context.Settings.Expose<BookingSettings>("bookings.settings.title");
            context.Templates.OnApply(template => new BookingImporter(db).ImportAsync(template.Data));
            new BookingEndpoints(context, () => DateTime.UtcNow).Map();
            context.Filters.AddShortcode("bookings", _ => BookingEndpoints.Link(context.Translations));
            context.RegisterAdminMenuItem("bookings.menu", CalendarIcon, "/admin/bookings", 16);
            context.RegisterDashboardWidget("bookings.dashboard.title", DashboardAsync, 20);
            context.Logger.Log("Bookings: visitors book at /book, or place [bookings] in a page.");
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            return Task.CompletedTask;
        }

        private static async Task<string> DashboardAsync()
        {
            var context = Context!;
            var now = DateTime.UtcNow;
            var week = now.AddDays(7);
            var upcoming = (await context.Database.WhereAsync<Booking>(booking => booking.StartsAt >= now && booking.StartsAt < week))
                .Where(booking => booking.Status != BookingStatus.Cancelled)
                .OrderBy(booking => booking.StartsAt)
                .ToList();
            var t = context.Translations;
            var pending = upcoming.Count(booking => booking.Status == BookingStatus.Pending);
            var lines = string.Concat(upcoming.Take(5).Select(booking =>
                $"<li>{WebUtility.HtmlEncode(t.Date(booking.StartsAt, "g"))} · {WebUtility.HtmlEncode(booking.Name)} · {WebUtility.HtmlEncode(booking.ServiceName)}</li>"));
            var summary = WebUtility.HtmlEncode(t.Get("bookings.dashboard.week", new { count = upcoming.Count, pending }));
            return $"<p><a href=\"/admin/bookings\">{summary}</a></p>" + (lines.Length > 0 ? $"<ul>{lines}</ul>" : "");
        }
    }
}
