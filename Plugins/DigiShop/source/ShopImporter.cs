using System.Globalization;
using System.Text.Json;
using DigiShop.Pages;
using SharpPress.Plugins;

namespace DigiShop
{
    public sealed class ShopImporter
    {
        private readonly IPluginDatabase _db;
        private readonly List<string> _problems = new();

        public ShopImporter(IPluginDatabase db)
        {
            _db = db;
        }

        public async Task<IReadOnlyList<string>> ImportAsync(JsonElement content)
        {
            if (content.ValueKind != JsonValueKind.Object)
                return new[] { "The starter content must be an object." };

            await ImportCategoriesAsync(Items(content, "categories"));
            await ImportShippingAsync(Items(content, "shippingMethods"));
            await ImportCouponsAsync(Items(content, "coupons"));
            await ImportProductsAsync(Items(content, "products"));
            return _problems;
        }

        private async Task ImportCategoriesAsync(List<JsonElement> items)
        {
            var pending = items.ToList();
            var progress = true;
            while (pending.Count > 0 && progress)
            {
                progress = false;
                foreach (var item in pending.ToList())
                {
                    var parent = Text(item, "parent", 128);
                    if (parent.Length > 0 && pending.Any(other => !ReferenceEquals(other, item) && SlugOf(other, "name") == parent) && await _db.FindAsync<ShopCategory>(category => category.Slug == parent) == null)
                        continue;

                    pending.Remove(item);
                    progress = true;
                    await AddCategoryAsync(item, parent);
                }
            }

            foreach (var item in pending)
                _problems.Add($"Category \"{Text(item, "name", 128)}\" could not be placed because its parent category is part of a loop.");
        }

        private async Task AddCategoryAsync(JsonElement item, string parentSlug)
        {
            var name = Text(item, "name", 128);
            var slug = SlugOf(item, "name");
            if (name.Length == 0 || slug.Length == 0)
            {
                _problems.Add("A category has no name.");
                return;
            }

            if (await _db.FindAsync<ShopCategory>(category => category.Slug == slug) != null)
                return;

            var parentId = 0;
            if (parentSlug.Length > 0)
            {
                var parent = await _db.FindAsync<ShopCategory>(category => category.Slug == parentSlug);
                if (parent == null)
                    _problems.Add($"Category \"{name}\" has a parent that does not exist: {parentSlug}.");
                parentId = parent?.Id ?? 0;
            }

            var image = Text(item, "image", 500);
            if (!ShopPageModel.IsSafeImage(image))
            {
                image = string.Empty;
                _problems.Add($"Category \"{name}\" has an image address that is not allowed.");
            }

            await _db.SaveAsync(new ShopCategory
            {
                Name = name,
                Slug = slug,
                ParentId = parentId,
                SortOrder = Whole(item, "sortOrder"),
                Description = Text(item, "description", 1000),
                ImageUrl = image
            });
        }

        private async Task ImportShippingAsync(List<JsonElement> items)
        {
            foreach (var item in items)
            {
                var name = Text(item, "name", 120);
                if (name.Length == 0)
                {
                    _problems.Add("A shipping method has no name.");
                    continue;
                }

                if (await _db.FindAsync<ShippingMethod>(method => method.Name == name) != null)
                    continue;

                await _db.SaveAsync(new ShippingMethod
                {
                    Name = name,
                    Kind = Text(item, "kind", 20).Equals("perKilogram", StringComparison.OrdinalIgnoreCase) ? ShippingKind.PerKilogram : ShippingKind.Flat,
                    Cost = Math.Max(0, Amount(item, "cost") ?? 0),
                    FreeOver = Math.Max(0, Amount(item, "freeOver") ?? 0),
                    IsActive = Flag(item, "isActive", true),
                    SortOrder = Whole(item, "sortOrder")
                });
            }
        }

        private async Task ImportCouponsAsync(List<JsonElement> items)
        {
            foreach (var item in items)
            {
                var code = Text(item, "code", 50).ToUpperInvariant();
                if (code.Length == 0)
                {
                    _problems.Add("A coupon has no code.");
                    continue;
                }

                if (await _db.FindAsync<Coupon>(coupon => coupon.Code == code) != null)
                    continue;

                await _db.SaveAsync(new Coupon
                {
                    Code = code,
                    Kind = Text(item, "kind", 20) switch
                    {
                        "fixed" => CouponKind.Fixed,
                        "freeShipping" => CouponKind.FreeShipping,
                        _ => CouponKind.Percent
                    },
                    Amount = Math.Max(0, Amount(item, "amount") ?? 0),
                    MinimumSubtotal = Math.Max(0, Amount(item, "minimumSubtotal") ?? 0),
                    UsageLimit = Whole(item, "usageLimit"),
                    ExpiresAt = When(item, "expiresAt"),
                    IsActive = Flag(item, "isActive", true)
                });
            }
        }

        private async Task ImportProductsAsync(List<JsonElement> items)
        {
            foreach (var item in items)
            {
                var name = Text(item, "name", 200);
                var slug = SlugOf(item, "slug", "name");
                if (name.Length == 0 || slug.Length == 0)
                {
                    _problems.Add("A product has no name.");
                    continue;
                }

                if (await _db.FindAsync<Product>(product => product.Slug == slug) != null)
                    continue;

                var image = Text(item, "image", 500);
                if (!ShopPageModel.IsSafeImage(image))
                {
                    image = string.Empty;
                    _problems.Add($"Product \"{name}\" has an image address that is not allowed.");
                }

                var categorySlug = Text(item, "category", 128);
                var category = categorySlug.Length == 0 ? null : await _db.FindAsync<ShopCategory>(entry => entry.Slug == categorySlug);
                if (categorySlug.Length > 0 && category == null)
                    _problems.Add($"Product \"{name}\" is in a category that does not exist: {categorySlug}.");

                var product = new Product
                {
                    Name = name,
                    Slug = slug,
                    Sku = Text(item, "sku", 100),
                    Summary = Text(item, "summary", 1000),
                    Description = Text(item, "description", 100000),
                    ImageUrl = image,
                    CategoryId = category?.Id ?? 0,
                    Price = Math.Max(0, Amount(item, "price") ?? 0),
                    SalePrice = Amount(item, "salePrice") is { } sale && sale >= 0 ? sale : null,
                    TrackStock = Flag(item, "trackStock", false),
                    Stock = Whole(item, "stock"),
                    Weight = Math.Max(0, Amount(item, "weight") ?? 0),
                    RequiresShipping = Flag(item, "requiresShipping", true),
                    IsActive = Flag(item, "isActive", true),
                    Brand = Text(item, "brand", 120),
                    IsFeatured = Flag(item, "featured", false),
                    SaleStartsAt = When(item, "saleStartsAt"),
                    SaleEndsAt = When(item, "saleEndsAt")
                };
                await _db.SaveAsync(product);

                await AddGalleryAsync(product.Id, item);
                await AddSpecificationsAsync(product.Id, item);
                await AddVariantsAsync(product.Id, item);
            }
        }

        private async Task AddGalleryAsync(int productId, JsonElement item)
        {
            if (!item.TryGetProperty("gallery", out var gallery) || gallery.ValueKind != JsonValueKind.Array)
                return;

            var order = 0;
            foreach (var entry in gallery.EnumerateArray())
            {
                var url = entry.ValueKind == JsonValueKind.String ? entry.GetString()?.Trim() ?? string.Empty : Text(entry, "url", 500);
                if (url.Length == 0)
                    continue;
                if (!ShopPageModel.IsSafeImage(url))
                {
                    _problems.Add("A gallery image address is not allowed.");
                    continue;
                }

                await _db.SaveAsync(new ProductImage
                {
                    ProductId = productId,
                    Url = url,
                    Alt = entry.ValueKind == JsonValueKind.Object ? Text(entry, "alt", 200) : string.Empty,
                    SortOrder = order++
                });
            }
        }

        private async Task AddSpecificationsAsync(int productId, JsonElement item)
        {
            if (!item.TryGetProperty("specifications", out var specifications))
                return;

            var order = 0;
            var rows = new List<(string Name, string Value)>();
            if (specifications.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in specifications.EnumerateObject())
                    rows.Add((property.Name, property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : property.Value.ToString()));
            }
            else if (specifications.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in specifications.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object))
                    rows.Add((Text(entry, "name", 120), Text(entry, "value", 200)));
            }

            foreach (var (name, value) in rows.Where(row => row.Name.Trim().Length > 0))
            {
                await _db.SaveAsync(new ProductAttribute
                {
                    ProductId = productId,
                    Name = Trim(name, 120),
                    Value = Trim(value, 200),
                    SortOrder = order++
                });
            }
        }

        private async Task AddVariantsAsync(int productId, JsonElement item)
        {
            var order = 0;
            foreach (var entry in Items(item, "variants"))
            {
                var name = Text(entry, "name", 120);
                if (name.Length == 0)
                {
                    _problems.Add("A product variant has no name.");
                    continue;
                }

                await _db.SaveAsync(new ProductVariant
                {
                    ProductId = productId,
                    Name = name,
                    Sku = Text(entry, "sku", 100),
                    Price = Amount(entry, "price") is { } price && price >= 0 ? price : null,
                    Stock = Whole(entry, "stock"),
                    SortOrder = order++
                });
            }
        }

        private static List<JsonElement> Items(JsonElement parent, string name)
        {
            if (!parent.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array)
                return new List<JsonElement>();
            return list.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object).ToList();
        }

        private static string SlugOf(JsonElement item, string name) => SlugOf(item, "slug", name);

        private static string SlugOf(JsonElement item, string slugName, string nameName)
        {
            var custom = Text(item, slugName, 200);
            return Trim(ShopPageModel.Slugify(custom.Length > 0 ? custom : Text(item, nameName, 200)), 180);
        }

        private static string Trim(string value, int max) => value.Length > max ? value[..max] : value;

        private static string Text(JsonElement item, string name, int max)
        {
            if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
                return string.Empty;
            return Trim((value.GetString() ?? string.Empty).Trim(), max);
        }

        private static bool Flag(JsonElement item, string name, bool fallback)
        {
            if (!item.TryGetProperty(name, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return fallback;
            return value.GetBoolean();
        }

        private static decimal? Amount(JsonElement item, string name)
        {
            if (!item.TryGetProperty(name, out var value))
                return null;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
                return number;
            return value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        }

        private static int Whole(JsonElement item, string name)
        {
            var amount = Amount(item, name) ?? 0;
            return (int)Math.Clamp(Math.Truncate(amount), int.MinValue, int.MaxValue);
        }

        private static DateTime? When(JsonElement item, string name)
        {
            var text = Text(item, name, 40);
            return text.Length > 0 && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var moment) ? moment : null;
        }
    }
}
