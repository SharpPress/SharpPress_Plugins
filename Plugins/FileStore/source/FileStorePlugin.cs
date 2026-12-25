using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using Microsoft.AspNetCore.Http;
using SharpPress.Localization;
using SharpPress.Models;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("DigiShop", MinVersion = "2.6.6")]

namespace FileStore
{
    public class FileStorePlugin : IPlugin
    {
        private const string Icon = "<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5\"/><path d=\"M12 11v6M9 14l3 3 3-3\"/></svg>";

        public static IPluginContext? Context { get; private set; }
        public static FileShop? Files { get; private set; }

        public string Name => "FileStore";
        public string Version => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(FileStorePlugin).Assembly)?.InformationalVersion.Split('+')[0] ?? string.Empty;
        public string Author => "SharpPress Team";
        public string? Description => "filestore.description";

        public async Task OnLoadAsync(IPluginContext context)
        {
            Context = context;
            await context.Database.MigrateAsync(1, async () =>
            {
                await context.Database.CreateTableAsync<StoreFile>();
                await context.Database.CreateTableAsync<FileDownload>();
                await context.Database.CreateIndexAsync<StoreFile>(nameof(StoreFile.ProductId));
                await context.Database.CreateIndexAsync<FileDownload>(nameof(FileDownload.OrderNumber));
            });
            context.Settings.Expose<FileStoreSettings>("filestore.settings.title");

            var files = new FileShop(new DatabaseFiles(context.Database), Path.Combine(context.DataDirectory, "files"), context.Translations,
                () => context.Settings.Get<FileStoreSettings>(), () => context.Plugins.Get<IShop>(), () => DateTime.UtcNow,
                LinkSecret(Path.Combine(context.DataDirectory, "link-secret")));
            Files = files;
            context.Templates.OnApply(template => files.ImportAsync(template.Data));
            context.Plugins.Provide<IOrderSection>(files);
            context.Events.On<OrderPaidEvent>(paid => files.PaidAsync(paid.Number));
            context.MapRoute("GET", FileShop.DownloadPattern, (HttpContext http, int id) => files.DownloadAsync(http, id), new PluginRouteOptions { AllowAnonymous = true });
            context.RegisterAdminMenuItem("filestore.menu", Icon, FileShop.AdminUrl, 14);
        }

        public static byte[] LinkSecret(string path)
        {
            try
            {
                if (File.Exists(path) && File.ReadAllBytes(path) is { Length: 32 } existing)
                    return existing;
            }
            catch (IOException)
            {
            }

            var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, secret);
            return secret;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync()
        {
            Context = null;
            Files = null;
            return Task.CompletedTask;
        }
    }

    public class FileStoreSettings
    {
        [Display(Name = "filestore.settings.maxUpload", Description = "filestore.settings.maxUploadHelp")]
        [Range(1, 2000)]
        public int MaxUploadMb { get; set; } = 200;

        [Display(Name = "filestore.settings.downloadLimit", Description = "filestore.settings.downloadLimitHelp")]
        [Range(0, 1000)]
        public int DownloadLimit { get; set; }

        [Display(Name = "filestore.settings.linkMinutes", Description = "filestore.settings.linkMinutesHelp")]
        [Range(1, 1440)]
        public int LinkMinutes { get; set; } = 10;

        [Display(Name = "filestore.settings.completeOrders", Description = "filestore.settings.completeOrdersHelp")]
        public bool CompleteFileOrders { get; set; } = true;
    }

    public class StoreFile : FeatherData
    {
        public int ProductId { get; set; }
        [StringLength(255)] public string FileName { get; set; } = string.Empty;
        [StringLength(64)] public string StoredName { get; set; } = string.Empty;
        [StringLength(120)] public string ContentType { get; set; } = "application/octet-stream";
        public long Size { get; set; }
        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    }

    public class FileDownload : FeatherData
    {
        [StringLength(32)] public string OrderNumber { get; set; } = string.Empty;
        public int FileId { get; set; }
        public int Count { get; set; }
        public DateTime LastAt { get; set; } = DateTime.UtcNow;
    }

    public interface IFileRows
    {
        Task<IReadOnlyList<StoreFile>> AllAsync();
        Task<IReadOnlyList<StoreFile>> ForProductsAsync(IReadOnlyCollection<int> productIds);
        Task<StoreFile?> FindAsync(int id);
        Task SaveAsync(StoreFile file);
        Task DeleteAsync(int id);
        Task<FileDownload?> DownloadsAsync(string orderNumber, int fileId);
        Task SaveAsync(FileDownload download);
    }

    public sealed class DatabaseFiles : IFileRows
    {
        private readonly IPluginDatabase _db;

        public DatabaseFiles(IPluginDatabase db) => _db = db;

        public async Task<IReadOnlyList<StoreFile>> AllAsync() => await _db.GetAllAsync<StoreFile>();

        public async Task<IReadOnlyList<StoreFile>> ForProductsAsync(IReadOnlyCollection<int> productIds)
            => (await _db.GetAllAsync<StoreFile>()).Where(file => productIds.Contains(file.ProductId)).ToList();

        public Task<StoreFile?> FindAsync(int id) => _db.GetAsync<StoreFile>(id);
        public Task SaveAsync(StoreFile file) => _db.SaveAsync(file);
        public Task DeleteAsync(int id) => _db.DeleteAsync<StoreFile>(id);

        public Task<FileDownload?> DownloadsAsync(string orderNumber, int fileId)
            => _db.FindAsync<FileDownload>(download => download.OrderNumber == orderNumber && download.FileId == fileId);

        public Task SaveAsync(FileDownload download) => _db.SaveAsync(download);
    }

    public sealed class FileShop : IOrderSection
    {
        public const string AdminUrl = "/admin/shop/files";
        public const string DownloadPattern = "/shop/files/{id:int}";
        private static readonly OrderStatus[] Unlocked = { OrderStatus.Paid, OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Completed };

        private readonly IFileRows _rows;
        private readonly string _folder;
        private readonly ITranslator _t;
        private readonly Func<FileStoreSettings> _settings;
        private readonly Func<IShop?> _shop;
        private readonly Func<DateTime> _clock;
        private readonly byte[] _secret;

        public FileShop(IFileRows rows, string folder, ITranslator translations, Func<FileStoreSettings> settings, Func<IShop?> shop, Func<DateTime> clock, byte[] secret)
        {
            _rows = rows;
            _folder = folder;
            _t = translations;
            _settings = settings;
            _shop = shop;
            _clock = clock;
            _secret = secret;
        }

        public string Signature(int fileId, string orderNumber, long expires)
        {
            using var hmac = new System.Security.Cryptography.HMACSHA256(_secret);
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{fileId}\n{orderNumber}\n{expires}"))).ToLowerInvariant();
        }

        public string Link(StoreFile file, ShopOrder order)
        {
            var expires = new DateTimeOffset(DateTime.SpecifyKind(_clock(), DateTimeKind.Utc)).AddMinutes(Math.Clamp(_settings().LinkMinutes, 1, 1440)).ToUnixTimeSeconds();
            return $"/shop/files/{file.Id}?order={Uri.EscapeDataString(order.Number)}&expires={expires}&sig={Signature(file.Id, order.Number, expires)}";
        }

        public bool ValidSignature(int fileId, string orderNumber, string expires, string signature)
        {
            if (!long.TryParse(expires, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var stamp) || signature.Length != 64)
                return false;
            if (new DateTimeOffset(DateTime.SpecifyKind(_clock(), DateTimeKind.Utc)).ToUnixTimeSeconds() > stamp)
                return false;
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Signature(fileId, orderNumber, stamp)), Encoding.ASCII.GetBytes(signature.ToLowerInvariant()));
        }

        public FileStoreSettings Settings => _settings();
        public IShop? Shop => _shop();

        public static bool IsUnlocked(OrderStatus status) => Unlocked.Contains(status);

        public string PathOf(StoreFile file) => Path.Combine(_folder, file.StoredName);

        public Task<IReadOnlyList<StoreFile>> AllAsync() => _rows.AllAsync();

        public static string SafeName(string name)
        {
            var clean = new string(Path.GetFileName(name ?? string.Empty).Select(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c) || c is '"' or '\\' or '/' ? '_' : c).ToArray()).Trim();
            if (clean.Length == 0)
                clean = "file";
            return clean.Length > 200 ? clean[..200] : clean;
        }

        public async Task<string?> AddAsync(int productId, string fileName, string contentType, long size, Func<Stream, Task> copy, bool fileOnly)
        {
            if (_shop() is not { } shop || (await shop.ProductsAsync()).All(product => product.Id != productId))
                return "filestore.error.product";
            if (size <= 0)
                return "filestore.error.empty";
            if (size > _settings().MaxUploadMb * 1024L * 1024L)
                return "filestore.error.tooBig";

            Directory.CreateDirectory(_folder);
            var stored = Guid.NewGuid().ToString("N");
            var path = Path.Combine(_folder, stored);
            try
            {
                await using (var target = File.Create(path))
                    await copy(target);
            }
            catch (IOException)
            {
                TryDelete(path);
                return "filestore.error.write";
            }

            await _rows.SaveAsync(new StoreFile
            {
                ProductId = productId,
                FileName = SafeName(fileName),
                StoredName = stored,
                ContentType = string.IsNullOrWhiteSpace(contentType) || contentType.Length > 120 ? "application/octet-stream" : contentType,
                Size = new FileInfo(path).Length,
                UploadedAt = _clock()
            });
            if (fileOnly)
                await shop.SetShippingAsync(productId, false);
            return null;
        }

        public async Task<IReadOnlyList<string>> ImportAsync(System.Text.Json.JsonElement data)
        {
            if (data.ValueKind != System.Text.Json.JsonValueKind.Object || !data.TryGetProperty("files", out var list) || list.ValueKind != System.Text.Json.JsonValueKind.Array)
                return new[] { "The starter content must have a list of files." };

            var problems = new List<string>();
            var products = _shop() is { } shop ? await shop.ProductsAsync() : Array.Empty<Product>();
            var existing = (await _rows.AllAsync()).Select(file => (file.ProductId, file.FileName)).ToHashSet();
            foreach (var item in list.EnumerateArray().Where(item => item.ValueKind == System.Text.Json.JsonValueKind.Object))
            {
                string Text(string key) => item.TryGetProperty(key, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
                var (slug, name, bytes) = (Text("product"), SafeName(Text("name")), Encoding.UTF8.GetBytes(Text("text")));
                if (products.FirstOrDefault(product => product.Slug == slug) is not { } product)
                {
                    problems.Add($"No product has the address \"{slug}\".");
                    continue;
                }

                if (!existing.Add((product.Id, name)))
                    continue;
                if (await AddAsync(product.Id, name, "text/plain; charset=utf-8", bytes.Length, target => target.WriteAsync(bytes).AsTask(), true) is { } problem)
                    problems.Add($"The file \"{name}\" could not be added: {_t[problem]}");
            }

            return problems;
        }

        public async Task DeleteAsync(int id)
        {
            if (await _rows.FindAsync(id) is not { } file)
                return;
            await _rows.DeleteAsync(id);
            TryDelete(PathOf(file));
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        public async Task<IReadOnlyList<StoreFile>> FilesForAsync(IReadOnlyList<ShopOrderItem> items)
        {
            var ids = items.Select(item => item.ProductId).Distinct().ToList();
            return ids.Count == 0 ? Array.Empty<StoreFile>() : (await _rows.ForProductsAsync(ids)).OrderBy(file => file.ProductId).ThenBy(file => file.Id).ToList();
        }

        public async Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var files = await FilesForAsync(items);
            if (files.Count == 0)
                return string.Empty;

            static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
            var html = new StringBuilder($"<section class=\"shop-files\"><h2>{E(_t["filestore.order.title"])}</h2>");
            if (!IsUnlocked(order.Status))
                return html.Append($"<p class=\"shop-help\">{E(_t["filestore.order.locked"])}</p></section>").ToString();

            var limit = _settings().DownloadLimit;
            html.Append("<ul class=\"shop-file-list\">");
            foreach (var file in files)
            {
                var used = (await _rows.DownloadsAsync(order.Number, file.Id))?.Count ?? 0;
                var left = limit > 0 ? _t.Get("filestore.order.left", new { count = Math.Max(0, limit - used) }) : string.Empty;
                var link = limit > 0 && used >= limit
                    ? $"<span dir=\"auto\">{E(file.FileName)}</span>"
                    : $"<a class=\"shop-button shop-button-quiet\" href=\"{E(Link(file, order))}\" download dir=\"auto\">{E(file.FileName)}</a>";
                html.Append($"<li>{link} <small>{E(Size(file.Size))}{(left.Length > 0 ? " · " + E(left) : "")}</small></li>");
            }
            return html.Append("</ul></section>").ToString();
        }

        public static string Size(long bytes) => bytes switch
        {
            >= 1024L * 1024 * 1024 => $"{bytes / 1024d / 1024 / 1024:0.#} GB",
            >= 1024L * 1024 => $"{bytes / 1024d / 1024:0.#} MB",
            >= 1024 => $"{bytes / 1024d:0.#} KB",
            _ => $"{bytes} B"
        };

        public async Task<(StoreFile? File, int Status)> AuthorizeAsync(int id, string orderNumber, string expires, string signature)
        {
            if (!ValidSignature(id, orderNumber, expires, signature))
                return (null, StatusCodes.Status401Unauthorized);
            if (_shop() is not { } shop || await _rows.FindAsync(id) is not { } file)
                return (null, StatusCodes.Status404NotFound);
            var order = await shop.FindOrderAsync(orderNumber);
            if (order == null)
                return (null, StatusCodes.Status404NotFound);
            if ((await shop.OrderItemsAsync(order.Id)).All(item => item.ProductId != file.ProductId))
                return (null, StatusCodes.Status404NotFound);
            if (!IsUnlocked(order.Status))
                return (null, StatusCodes.Status403Forbidden);

            var limit = _settings().DownloadLimit;
            var record = await _rows.DownloadsAsync(order.Number, file.Id) ?? new FileDownload { OrderNumber = order.Number, FileId = file.Id };
            if (limit > 0 && record.Count >= limit)
                return (null, StatusCodes.Status403Forbidden);
            if (!File.Exists(PathOf(file)))
                return (null, StatusCodes.Status410Gone);

            record.Count++;
            record.LastAt = _clock();
            await _rows.SaveAsync(record);
            return (file, StatusCodes.Status200OK);
        }

        public async Task DownloadAsync(HttpContext http, int id)
        {
            var (file, status) = await AuthorizeAsync(id, http.Request.Query["order"].ToString(), http.Request.Query["expires"].ToString(), http.Request.Query["sig"].ToString());
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Robots-Tag"] = "noindex";
            if (file == null)
            {
                http.Response.StatusCode = status;
                http.Response.ContentType = "text/plain; charset=utf-8";
                await http.Response.WriteAsync(_t[status switch
                {
                    StatusCodes.Status401Unauthorized => "filestore.download.expired",
                    StatusCodes.Status403Forbidden => "filestore.download.closed",
                    _ => "filestore.download.missing"
                }]);
                return;
            }

            http.Response.ContentType = file.ContentType;
            http.Response.Headers.ContentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("attachment") { FileNameStar = file.FileName, FileName = Ascii(file.FileName) }.ToString();
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            await http.Response.SendFileAsync(PathOf(file), http.RequestAborted);
        }

        private static string Ascii(string name)
        {
            var ascii = new string(name.Select(c => c is >= ' ' and < (char)127 && c != '"' ? c : '_').ToArray());
            return ascii.Length == 0 ? "file" : ascii;
        }

        public async Task PaidAsync(string orderNumber)
        {
            if (!_settings().CompleteFileOrders || _shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order || order.Status != OrderStatus.Paid)
                return;
            var items = await shop.OrderItemsAsync(order.Id);
            var withFiles = (await FilesForAsync(items)).Select(file => file.ProductId).ToHashSet();
            var products = (await shop.ProductsAsync()).ToDictionary(product => product.Id);
            if (items.Count > 0 && items.All(item => withFiles.Contains(item.ProductId) && products.TryGetValue(item.ProductId, out var product) && !product.RequiresShipping))
                await shop.SetStatusAsync(order.Number, OrderStatus.Completed);
        }
    }
}
