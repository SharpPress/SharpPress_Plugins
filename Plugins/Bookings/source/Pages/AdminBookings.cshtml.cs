using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;

namespace Bookings.Pages
{
    public class AdminBookingsModel : PageModel
    {
        public static readonly string[] Tabs = { "upcoming", "past", "services", "hours" };

        private readonly IUserService _users;

        public AdminBookingsModel(IUserService users)
        {
            _users = users;
        }

        public ITranslator T => BookingsPlugin.Context!.Translations;
        private IPluginDatabase Db => BookingsPlugin.Context!.Database;

        public string ActiveTab { get; private set; } = "upcoming";
        public IReadOnlyList<Booking> Bookings { get; private set; } = Array.Empty<Booking>();
        public IReadOnlyList<BookingService> Services { get; private set; } = Array.Empty<BookingService>();
        public IReadOnlyList<OpeningHour> Hours { get; private set; } = Array.Empty<OpeningHour>();

        [TempData]
        public string? Flash { get; set; }

        [TempData]
        public string? FlashError { get; set; }

        public static string PickTab(string? tab) => Tabs.Contains(tab) ? tab! : "upcoming";

        public async Task<IActionResult> OnGetAsync(string? tab)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            ActiveTab = PickTab(tab);
            var now = DateTime.UtcNow;
            var all = await Db.GetAllAsync<Booking>();
            Bookings = ActiveTab == "past"
                ? all.Where(booking => booking.StartsAt < now).OrderByDescending(booking => booking.StartsAt).Take(200).ToList()
                : all.Where(booking => booking.StartsAt >= now).OrderBy(booking => booking.StartsAt).ToList();
            Services = (await Db.GetAllAsync<BookingService>()).OrderBy(service => service.SortOrder).ThenBy(service => service.Name).ToList();
            Hours = await Db.GetAllAsync<OpeningHour>();
            return Page();
        }

        public OpeningHour? HoursFor(int day) => Hours.FirstOrDefault(hour => hour.Day == day);

        public async Task<IActionResult> OnPostStatusAsync(int id, BookingStatus status, string? tab)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (await Db.GetAsync<Booking>(id) is { } booking && Enum.IsDefined(status))
            {
                booking.Status = status;
                await Db.SaveAsync(booking);
                Flash = T["bookings.admin.saved"];
            }
            return RedirectToPage(new { tab = PickTab(tab) });
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id, string? tab)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Db.DeleteAsync<Booking>(id);
            Flash = T["bookings.admin.deleted"];
            return RedirectToPage(new { tab = PickTab(tab) });
        }

        public async Task<IActionResult> OnPostServiceAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var form = Request.Form;
            var name = form["name"].ToString().Trim();
            if (name.Length == 0 || name.Length > 120)
            {
                FlashError = T["bookings.admin.nameRequired"];
                return RedirectToPage(new { tab = "services" });
            }

            var service = id > 0 ? await Db.GetAsync<BookingService>(id) ?? new BookingService() : new BookingService();
            service.Name = name;
            service.Description = form["description"].ToString().Trim();
            service.DurationMinutes = Math.Clamp(int.TryParse(form["duration"], out var minutes) ? minutes : 60, 5, 24 * 60);
            var price = form["price"].ToString().Trim();
            service.Price = price.Length > 60 ? price[..60] : price;
            service.SortOrder = int.TryParse(form["order"], out var order) ? order : 0;
            await Db.SaveAsync(service);
            Flash = T[id > 0 ? "bookings.admin.saved" : "bookings.admin.added"];
            return RedirectToPage(new { tab = "services" });
        }

        public async Task<IActionResult> OnPostToggleServiceAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (await Db.GetAsync<BookingService>(id) is { } service)
            {
                service.IsActive = !service.IsActive;
                await Db.SaveAsync(service);
                Flash = T["bookings.admin.saved"];
            }
            return RedirectToPage(new { tab = "services" });
        }

        public async Task<IActionResult> OnPostDeleteServiceAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await Db.DeleteAsync<BookingService>(id);
            Flash = T["bookings.admin.deleted"];
            return RedirectToPage(new { tab = "services" });
        }

        public async Task<IActionResult> OnPostHoursAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var form = Request.Form;
            var plan = new List<OpeningHour>();
            for (var day = 0; day < 7; day++)
            {
                if (!form[$"open{day}"].Contains("true"))
                    continue;
                var opens = BookingRules.Clock(form[$"opens{day}"]);
                var closes = BookingRules.Clock(form[$"closes{day}"]);
                if (opens is not { } start || closes is not { } end || end <= start)
                {
                    FlashError = T["bookings.admin.badHours"];
                    return RedirectToPage(new { tab = "hours" });
                }
                plan.Add(new OpeningHour { Day = day, Opens = start.ToString("HH:mm"), Closes = end.ToString("HH:mm") });
            }

            foreach (var old in await Db.GetAllAsync<OpeningHour>())
                await Db.DeleteAsync<OpeningHour>(old.Id);
            foreach (var hour in plan)
                await Db.SaveAsync(hour);
            Flash = T["bookings.admin.saved"];
            return RedirectToPage(new { tab = "hours" });
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
