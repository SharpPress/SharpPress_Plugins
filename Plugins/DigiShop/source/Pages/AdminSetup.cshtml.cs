using Microsoft.AspNetCore.Mvc;
using SharpPress.Services;

namespace DigiShop.Pages
{
    public class AdminSetupModel : ShopPageModel
    {
        public AdminSetupModel(IUserService users) : base(users)
        {
        }

        public IReadOnlyList<ShopCategory> Categories { get; private set; } = Array.Empty<ShopCategory>();
        public IReadOnlyList<Coupon> Coupons { get; private set; } = Array.Empty<Coupon>();
        public IReadOnlyList<ShippingMethod> Shipping { get; private set; } = Array.Empty<ShippingMethod>();
        public IReadOnlyList<TaxRate> Taxes { get; private set; } = Array.Empty<TaxRate>();

        public ShopCategory EditingCategory { get; private set; } = new();

        public async Task<IActionResult> OnGetAsync(int? category)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Categories = await Shop.CategoriesAsync();
            if (category is { } categoryId && Categories.FirstOrDefault(item => item.Id == categoryId) is { } found)
                EditingCategory = found;
            Coupons = (await Db.GetAllAsync<Coupon>()).OrderBy(coupon => coupon.Code).ToList();
            Shipping = (await Db.GetAllAsync<ShippingMethod>()).OrderBy(method => method.SortOrder).ToList();
            Taxes = (await Db.GetAllAsync<TaxRate>()).OrderBy(rate => rate.Country).ThenBy(rate => rate.Region).ToList();
            return Page();
        }

        private IActionResult Done(string key, string section)
        {
            Flash = T[key];
            return Redirect("/admin/shop/setup#" + section);
        }

        private IActionResult Problem(string key, string section)
        {
            FlashError = T[key];
            return Redirect("/admin/shop/setup#" + section);
        }

        public IEnumerable<ShopCategory> ParentChoices(ShopCategory editing)
            => Categories.Where(category => editing.Id == 0 || !DescendsFrom(category, editing.Id, Categories));

        public static bool DescendsFrom(ShopCategory category, int ancestorId, IReadOnlyList<ShopCategory> all)
        {
            var seen = new HashSet<int>();
            for (var current = category; current != null && seen.Add(current.Id); current = all.FirstOrDefault(item => item.Id == current.ParentId))
            {
                if (current.Id == ancestorId)
                    return true;
            }
            return false;
        }

        public async Task<IActionResult> OnPostCategoryAsync(int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var category = id > 0 ? await Db.GetAsync<ShopCategory>(id) : new ShopCategory();
            if (category == null)
                return RedirectToPage();

            var name = Text("name", 128);
            if (name.Length == 0)
                return Problem("digishop.setup.nameRequired", "categories");

            var image = Text("imageUrl", 500);
            if (!IsSafeImage(image))
                return Problem("digishop.products.badImage", "categories");

            var all = await Shop.CategoriesAsync();
            var parentId = Int("parentId");
            var parent = all.FirstOrDefault(item => item.Id == parentId);
            if (parent == null)
                parentId = 0;
            else if (category.Id > 0 && DescendsFrom(parent, category.Id, all))
                return Problem("digishop.setup.badParent", "categories");

            var slug = Slugify(Text("slug", 128) is { Length: > 0 } custom ? custom : name);
            var taken = await Db.FindAsync<ShopCategory>(item => item.Slug == slug);
            if (taken != null && taken.Id != category.Id)
                slug = $"{slug}-{ShopService.NewToken(2)}";

            category.Name = name;
            category.Slug = slug;
            category.ParentId = parentId;
            category.SortOrder = Int("sortOrder");
            category.Description = Text("description", 1000);
            category.ImageUrl = image;
            await Db.SaveAsync(category);
            return Done(id > 0 ? "digishop.setup.saved" : "digishop.setup.added", "categories");
        }

        public async Task<IActionResult> OnPostCouponAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var code = Text("code", 50).ToUpperInvariant();
            if (code.Length == 0 || code.Any(char.IsWhiteSpace))
                return Problem("digishop.setup.codeRequired", "coupons");
            if (await Shop.FindCouponAsync(code) != null)
                return Problem("digishop.setup.codeTaken", "coupons");

            var kind = Enum.TryParse<CouponKind>(Request.Form["kind"], out var parsed) && Enum.IsDefined(parsed) ? parsed : CouponKind.Percent;
            var amount = Math.Max(0, Decimal("amount"));
            if (kind == CouponKind.Percent && amount > 100)
                return Problem("digishop.setup.percentTooHigh", "coupons");

            DateTime? expires = DateTime.TryParse(Request.Form["expiresAt"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var date) ? date.Date.AddDays(1).AddTicks(-1) : null;
            await Db.SaveAsync(new Coupon
            {
                Code = code,
                Kind = kind,
                Amount = amount,
                MinimumSubtotal = Math.Max(0, Decimal("minimum")),
                UsageLimit = Math.Max(0, Int("usageLimit")),
                ExpiresAt = expires
            });
            return Done("digishop.setup.added", "coupons");
        }

        public async Task<IActionResult> OnPostShippingAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var name = Text("name", 120);
            if (name.Length == 0)
                return Problem("digishop.setup.nameRequired", "shipping");

            var kind = Enum.TryParse<ShippingKind>(Request.Form["kind"], out var parsed) && Enum.IsDefined(parsed) ? parsed : ShippingKind.Flat;
            var countries = string.Join(",", Text("countries", 200).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(code => code.Length == 2).Select(code => code.ToUpperInvariant()));
            await Db.SaveAsync(new ShippingMethod
            {
                Name = name,
                Kind = kind,
                Cost = Math.Max(0, Decimal("cost")),
                FreeOver = Math.Max(0, Decimal("freeOver")),
                Countries = countries,
                SortOrder = Int("sortOrder")
            });
            return Done("digishop.setup.added", "shipping");
        }

        public async Task<IActionResult> OnPostTaxAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var rate = Decimal("rate");
            if (rate < 0 || rate > 100)
                return Problem("digishop.setup.rateRange", "taxes");

            var country = Text("country", 2).ToUpperInvariant();
            await Db.SaveAsync(new TaxRate
            {
                Name = Text("name", 120),
                Country = country.Length == 2 ? country : string.Empty,
                Region = Text("region", 120),
                Rate = rate,
                AppliesToShipping = Bool("appliesToShipping")
            });
            return Done("digishop.setup.added", "taxes");
        }

        public async Task<IActionResult> OnPostToggleAsync(string kind, int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (kind == "coupon" && await Db.GetAsync<Coupon>(id) is { } coupon)
            {
                coupon.IsActive = !coupon.IsActive;
                await Db.SaveAsync(coupon);
                return Done("digishop.setup.saved", "coupons");
            }

            if (kind == "shipping" && await Db.GetAsync<ShippingMethod>(id) is { } method)
            {
                method.IsActive = !method.IsActive;
                await Db.SaveAsync(method);
                return Done("digishop.setup.saved", "shipping");
            }

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(string kind, int id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            switch (kind)
            {
                case "category":
                    foreach (var product in await Db.WhereAsync<Product>(product => product.CategoryId == id))
                    {
                        product.CategoryId = 0;
                        await Db.SaveAsync(product);
                    }
                    var removed = await Db.GetAsync<ShopCategory>(id);
                    foreach (var child in await Db.WhereAsync<ShopCategory>(child => child.ParentId == id))
                    {
                        child.ParentId = removed?.ParentId ?? 0;
                        await Db.SaveAsync(child);
                    }
                    await Db.DeleteAsync<ShopCategory>(id);
                    return Done("digishop.setup.deleted", "categories");
                case "coupon":
                    await Db.DeleteAsync<Coupon>(id);
                    return Done("digishop.setup.deleted", "coupons");
                case "shipping":
                    await Db.DeleteAsync<ShippingMethod>(id);
                    return Done("digishop.setup.deleted", "shipping");
                case "tax":
                    await Db.DeleteAsync<TaxRate>(id);
                    return Done("digishop.setup.deleted", "taxes");
                default:
                    return RedirectToPage();
            }
        }
    }
}
