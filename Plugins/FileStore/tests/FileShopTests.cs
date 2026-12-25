using DigiShop;
using DigiShop.Payments;
using SharpPress.Localization;
using Xunit;

namespace FileStore.Tests
{
    public sealed class Text : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => key;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => false;
    }

    public sealed class MemoryFiles : IFileRows
    {
        private int _next = 1;
        public List<StoreFile> Files { get; } = new();
        public List<FileDownload> Downloads { get; } = new();

        public Task<IReadOnlyList<StoreFile>> AllAsync() => Task.FromResult<IReadOnlyList<StoreFile>>(Files.ToList());
        public Task<IReadOnlyList<StoreFile>> ForProductsAsync(IReadOnlyCollection<int> productIds) => Task.FromResult<IReadOnlyList<StoreFile>>(Files.Where(file => productIds.Contains(file.ProductId)).ToList());
        public Task<StoreFile?> FindAsync(int id) => Task.FromResult(Files.FirstOrDefault(file => file.Id == id));
        public Task SaveAsync(StoreFile file) { if (file.Id == 0) file.Id = _next++; Files.RemoveAll(f => f.Id == file.Id); Files.Add(file); return Task.CompletedTask; }
        public Task DeleteAsync(int id) { Files.RemoveAll(file => file.Id == id); return Task.CompletedTask; }
        public Task<FileDownload?> DownloadsAsync(string orderNumber, int fileId) => Task.FromResult(Downloads.FirstOrDefault(d => d.OrderNumber == orderNumber && d.FileId == fileId));
        public Task SaveAsync(FileDownload download) { if (!Downloads.Contains(download)) Downloads.Add(download); return Task.CompletedTask; }
    }

    public sealed class Shop : IShop
    {
        public Dictionary<string, ShopOrder> Orders { get; } = new();
        public Dictionary<int, List<ShopOrderItem>> Items { get; } = new();
        public List<Product> Catalog { get; } = new();
        public List<(string Order, OrderStatus Status)> Statuses { get; } = new();
        public string Currency => "IRT";
        public string FormatMoney(decimal amount) => amount.ToString();
        public Task<ShopOrder?> FindOrderAsync(string number) => Task.FromResult(Orders.GetValueOrDefault(number));
        public Task<IReadOnlyList<ShopOrderItem>> OrderItemsAsync(int orderId) => Task.FromResult<IReadOnlyList<ShopOrderItem>>(Items.GetValueOrDefault(orderId) ?? new List<ShopOrderItem>());
        public Task<bool> ApplyPaymentAsync(string orderNumber, string gatewayId, PaymentResult result) => Task.FromResult(true);
        public Task<bool> SetStatusAsync(string orderNumber, OrderStatus status) { Statuses.Add((orderNumber, status)); Orders[orderNumber].Status = status; return Task.FromResult(true); }
        public Task<IReadOnlyList<Product>> ProductsAsync() => Task.FromResult<IReadOnlyList<Product>>(Catalog);
        public Task<bool> SetShippingAsync(int productId, bool requiresShipping)
        {
            var product = Catalog.FirstOrDefault(item => item.Id == productId);
            if (product != null)
                product.RequiresShipping = requiresShipping;
            return Task.FromResult(product != null);
        }
    }

    public sealed class FileShopTests : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("filestore-").FullName;
        private readonly MemoryFiles _rows = new();
        private readonly Shop _shop = new();
        private readonly FileStoreSettings _settings = new();

        public FileShopTests()
        {
            _shop.Catalog.Add(new Product { Id = 1, Name = "Guide" });
            _shop.Catalog.Add(new Product { Id = 2, Name = "Mug", RequiresShipping = true });
            _shop.Orders["A1"] = new ShopOrder { Id = 10, Number = "A1", AccessKey = "secret", Status = OrderStatus.Paid };
            _shop.Items[10] = new List<ShopOrderItem> { new() { OrderId = 10, ProductId = 1, Quantity = 1 } };
        }

        public void Dispose() => Directory.Delete(_folder, true);

        private static readonly byte[] Secret = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        private DateTime _now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        private FileShop Files() => new(_rows, _folder, new Text(), () => _settings, () => _shop, () => _now, Secret);

        private static Dictionary<string, string> Query(string link)
            => link[(link.IndexOf('?') + 1)..].Split('&').Select(part => part.Split('=')).ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));

        private Task<(StoreFile? File, int Status)> Download(FileShop files, int id, string order = "A1")
        {
            var query = Query(files.Link(new StoreFile { Id = id }, new ShopOrder { Number = order }));
            return files.AuthorizeAsync(id, query["order"], query["expires"], query["sig"]);
        }

        private static Func<Stream, Task> Bytes(string text) => target => target.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text)).AsTask();

        [Fact]
        public async Task Upload_stores_the_file_outside_the_name_and_marks_the_product_download_only()
        {
            var files = Files();

            Assert.Null(await files.AddAsync(1, "..\\evil/Guide \"1\".pdf", "application/pdf", 5, Bytes("hello"), true));

            var file = Assert.Single(_rows.Files);
            Assert.Equal("Guide _1_.pdf", file.FileName);
            Assert.Equal(32, file.StoredName.Length);
            Assert.Equal("hello", File.ReadAllText(files.PathOf(file)));
            Assert.False(_shop.Catalog[0].RequiresShipping);
        }

        [Fact]
        public async Task A_template_adds_sample_files_once()
        {
            _shop.Catalog[1].Slug = "mug";
            var files = Files();
            using var content = System.Text.Json.JsonDocument.Parse("""{"files":[{"product":"mug","name":"Read me.txt","text":"Hello"},{"product":"other","name":"a.txt","text":"a"},{"product":"mug","name":"empty.txt"}]}""");
            Assert.Equal(2, (await files.ImportAsync(content.RootElement)).Count);
            Assert.Equal(2, (await files.ImportAsync(content.RootElement)).Count);

            var file = Assert.Single(_rows.Files);
            Assert.Equal((2, "Read me.txt", "Hello"), (file.ProductId, file.FileName, File.ReadAllText(files.PathOf(file))));
            Assert.False(_shop.Catalog[1].RequiresShipping);
            using var other = System.Text.Json.JsonDocument.Parse("[]");
            Assert.Single(await files.ImportAsync(other.RootElement));
        }

        [Fact]
        public async Task Upload_refuses_unknown_products_empty_and_big_files()
        {
            var files = Files();
            _settings.MaxUploadMb = 1;

            Assert.Equal("filestore.error.product", await files.AddAsync(99, "a", "", 5, Bytes("hello"), true));
            Assert.Equal("filestore.error.empty", await files.AddAsync(1, "a", "", 0, Bytes(""), true));
            Assert.Equal("filestore.error.tooBig", await files.AddAsync(1, "a", "", 2 * 1024 * 1024, Bytes("x"), true));
            Assert.Empty(_rows.Files);
            Assert.Empty(Directory.GetFiles(_folder));
        }

        [Fact]
        public async Task Keeping_shipping_leaves_the_product_alone()
        {
            await Files().AddAsync(2, "manual.pdf", "", 3, Bytes("abc"), false);

            Assert.True(_shop.Catalog[1].RequiresShipping);
        }

        [Fact]
        public async Task Paid_buyer_can_download_and_others_cannot()
        {
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "application/pdf", 5, Bytes("hello"), true);
            var id = _rows.Files[0].Id;

            Assert.Equal(200, (await Download(files, id)).Status);
            Assert.Equal(404, (await Download(files, id, "nope")).Status);
            Assert.Equal(404, (await Download(files, 999)).Status);

            _shop.Orders["A1"].Status = OrderStatus.Pending;
            Assert.Equal(403, (await Download(files, id)).Status);
        }

        [Fact]
        public async Task Links_are_signed_and_expire()
        {
            _settings.LinkMinutes = 10;
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            var id = _rows.Files[0].Id;
            var link = files.Link(_rows.Files[0], _shop.Orders["A1"]);
            var query = Query(link);

            Assert.DoesNotContain("secret", link);
            Assert.Equal(200, (await files.AuthorizeAsync(id, "A1", query["expires"], query["sig"])).Status);
            Assert.Equal(401, (await files.AuthorizeAsync(id, "A1", query["expires"], query["sig"].Replace(query["sig"][0], query["sig"][0] == 'a' ? 'b' : 'a'))).Status);
            Assert.Equal(401, (await files.AuthorizeAsync(id, "A1", (long.Parse(query["expires"]) + 3600).ToString(), query["sig"])).Status);
            Assert.Equal(401, (await files.AuthorizeAsync(id, "B2", query["expires"], query["sig"])).Status);
            Assert.Equal(401, (await files.AuthorizeAsync(id + 1, "A1", query["expires"], query["sig"])).Status);
            Assert.Equal(401, (await files.AuthorizeAsync(id, "A1", "", "")).Status);
            Assert.Equal(401, (await files.AuthorizeAsync(id, "A1", "-5", query["sig"])).Status);

            _now = _now.AddMinutes(11);
            Assert.Equal(401, (await files.AuthorizeAsync(id, "A1", query["expires"], query["sig"])).Status);
        }

        [Fact]
        public async Task Another_secret_does_not_accept_the_link()
        {
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            var query = Query(files.Link(_rows.Files[0], _shop.Orders["A1"]));
            var other = new FileShop(_rows, _folder, new Text(), () => _settings, () => _shop, () => _now, new byte[32]);

            Assert.Equal(401, (await other.AuthorizeAsync(_rows.Files[0].Id, "A1", query["expires"], query["sig"])).Status);
        }

        [Fact]
        public void Secret_is_made_once_and_kept()
        {
            var path = Path.Combine(_folder, "keys", "link-secret");
            var first = FileStorePlugin.LinkSecret(path);
            var second = FileStorePlugin.LinkSecret(path);

            Assert.Equal(32, first.Length);
            Assert.Equal(first, second);
        }

        [Fact]
        public async Task A_file_of_another_product_is_not_given()
        {
            var files = Files();
            await files.AddAsync(2, "other.pdf", "", 3, Bytes("abc"), false);

            Assert.Equal(404, (await Download(files, _rows.Files[0].Id)).Status);
        }

        [Fact]
        public async Task Download_limit_is_counted()
        {
            _settings.DownloadLimit = 2;
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            var id = _rows.Files[0].Id;

            Assert.Equal(200, (await Download(files, id)).Status);
            Assert.Equal(200, (await Download(files, id)).Status);
            Assert.Equal(403, (await Download(files, id)).Status);
            Assert.Equal(2, _rows.Downloads.Single().Count);
        }

        [Fact]
        public async Task Missing_file_on_disk_is_gone()
        {
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            File.Delete(files.PathOf(_rows.Files[0]));

            Assert.Equal(410, (await Download(files, _rows.Files[0].Id)).Status);
        }

        [Fact]
        public async Task Delete_removes_the_row_and_the_file()
        {
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            var path = files.PathOf(_rows.Files[0]);

            await files.DeleteAsync(_rows.Files[0].Id);
            await files.DeleteAsync(12345);

            Assert.Empty(_rows.Files);
            Assert.False(File.Exists(path));
        }

        [Fact]
        public async Task Order_page_shows_links_only_when_paid()
        {
            var files = Files();
            Assert.Equal(string.Empty, await files.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]));

            await files.AddAsync(1, "tips & tricks.pdf", "", 5, Bytes("hello"), true);
            var paid = await files.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]);
            Assert.Contains("/shop/files/1?order=A1&amp;expires=", paid);
            Assert.Contains("&amp;sig=", paid);
            Assert.DoesNotContain("secret", paid);
            Assert.Contains("tips &amp; tricks.pdf", paid);

            _shop.Orders["A1"].Status = OrderStatus.Pending;
            var pending = await files.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]);
            Assert.Contains("filestore.order.locked", pending);
            Assert.DoesNotContain("/shop/files/", pending);
        }

        [Fact]
        public async Task Order_page_hides_the_link_when_the_limit_is_used()
        {
            _settings.DownloadLimit = 1;
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            await Download(files, _rows.Files[0].Id);

            Assert.DoesNotContain("/shop/files/", await files.HtmlAsync(_shop.Orders["A1"], _shop.Items[10]));
        }

        [Fact]
        public async Task File_only_paid_orders_are_completed()
        {
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);

            await files.PaidAsync("A1");

            Assert.Equal(("A1", OrderStatus.Completed), Assert.Single(_shop.Statuses));
        }

        [Fact]
        public async Task Orders_with_shipped_items_or_the_setting_off_are_left_alone()
        {
            var files = Files();
            await files.AddAsync(1, "guide.pdf", "", 5, Bytes("hello"), true);
            _shop.Items[10].Add(new ShopOrderItem { OrderId = 10, ProductId = 2, Quantity = 1 });
            await files.PaidAsync("A1");

            _shop.Items[10].RemoveAt(1);
            _settings.CompleteFileOrders = false;
            await files.PaidAsync("A1");
            await files.PaidAsync("missing");

            Assert.Empty(_shop.Statuses);
        }

        [Theory]
        [InlineData(500, "500 B")]
        [InlineData(2048, "2 KB")]
        [InlineData(5 * 1024 * 1024, "5 MB")]
        [InlineData(3L * 1024 * 1024 * 1024, "3 GB")]
        public void Size_is_readable(long bytes, string text) => Assert.Equal(text, FileShop.Size(bytes));

        [Fact]
        public void Empty_names_get_a_default() => Assert.Equal("file", FileShop.SafeName("  "));
    }
}
