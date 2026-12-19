using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DigiShop;
using DigiShop.Extensions;
using DigiShop.Payments;
using SharpPress.Localization;
using SharpPress.Plugins;

namespace RankRun
{
    public interface IRankRows
    {
        Task<IReadOnlyList<RankProduct>> ProductsAsync();
        Task SaveAsync(RankProduct product);
        Task DeleteProductAsync(int id);
        Task<IReadOnlyList<RankDelivery>> DeliveriesAsync();
        Task<IReadOnlyList<RankDelivery>> DeliveriesAsync(string orderNumber);
        Task<RankDelivery?> DeliveryAsync(int id);
        Task SaveAsync(RankDelivery delivery);
    }

    public sealed class DatabaseRows : IRankRows
    {
        private readonly IPluginDatabase _db;

        public DatabaseRows(IPluginDatabase db) => _db = db;

        public async Task<IReadOnlyList<RankProduct>> ProductsAsync() => await _db.GetAllAsync<RankProduct>();
        public Task SaveAsync(RankProduct product) => _db.SaveAsync(product);
        public Task DeleteProductAsync(int id) => _db.DeleteAsync<RankProduct>(id);
        public async Task<IReadOnlyList<RankDelivery>> DeliveriesAsync() => await _db.GetAllAsync<RankDelivery>();
        public async Task<IReadOnlyList<RankDelivery>> DeliveriesAsync(string orderNumber) => await _db.WhereAsync<RankDelivery>(delivery => delivery.OrderNumber == orderNumber);
        public Task<RankDelivery?> DeliveryAsync(int id) => _db.GetAsync<RankDelivery>(id);
        public Task SaveAsync(RankDelivery delivery) => _db.SaveAsync(delivery);
    }

    public sealed class RankService : IOrderSection
    {
        public const string PlayerKey = "player";
        public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(1);
        public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);
        public const int MaxLinesPerDelivery = 200;
        private static readonly Regex SafeName = new("^[A-Za-z0-9_.\\-]{1,32}$", RegexOptions.CultureInvariant);
        private static readonly OrderStatus[] PaidStatuses = { OrderStatus.Paid, OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Completed };

        private readonly IRankRows _rows;
        private readonly IGameServers _servers;
        private readonly Func<IShop?> _shop;
        private readonly ITranslator _t;
        private readonly Func<DateTime> _clock;
        private readonly Action<string> _log;
        private readonly Func<IReadOnlyList<int>, Task> _syncField;
        private readonly SemaphoreSlim _gate = new(1, 1);

        public RankService(IRankRows rows, IGameServers servers, Func<IShop?> shop, ITranslator translations, Func<DateTime> clock, Action<string> log, Func<IReadOnlyList<int>, Task> syncField)
        {
            _rows = rows;
            _servers = servers;
            _shop = shop;
            _t = translations;
            _clock = clock;
            _log = log;
            _syncField = syncField;
        }

        public IGameServers Servers => _servers;

        public static bool IsSafePlayer(string? player) => player != null && SafeName.IsMatch(player);

        public static IReadOnlyList<string> Render(string template, string player, string order, string product, int quantity)
        {
            var lines = new List<string>();
            foreach (var raw in template.Replace("\r", string.Empty).Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                    continue;
                if (line.StartsWith('/'))
                    line = line[1..].TrimStart();
                line = line.Replace("{player}", player, StringComparison.OrdinalIgnoreCase)
                    .Replace("{order}", order, StringComparison.OrdinalIgnoreCase)
                    .Replace("{product}", product.Replace('\n', ' ').Replace('\r', ' '), StringComparison.OrdinalIgnoreCase)
                    .Replace("{quantity}", quantity.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
                if (line.Length > 0)
                    lines.Add(line);
            }
            return lines;
        }

        public static IReadOnlyList<string> Repeat(IReadOnlyList<string> lines, int quantity)
        {
            var result = new List<string>();
            for (var i = 0; i < Math.Clamp(quantity, 1, 100); i++)
                result.AddRange(lines);
            return result.Take(MaxLinesPerDelivery).ToList();
        }

        public Task<IReadOnlyList<RankProduct>> ProductsAsync() => _rows.ProductsAsync();

        public async Task<RankProduct?> ProductAsync(int productId) => (await _rows.ProductsAsync()).FirstOrDefault(item => item.ProductId == productId);

        public static bool IsEmpty(RankProduct product)
            => product.Commands.Trim().Length == 0 && product.UndoCommands.Trim().Length == 0 && product.ExpireCommands.Trim().Length == 0;

        public async Task<string?> SaveProductAsync(int productId, string server, string serverName, string commands, string undo, int days, string expire)
        {
            var existing = await ProductAsync(productId);
            var row = existing ?? new RankProduct { ProductId = productId };
            row.Server = server.Trim();
            row.ServerName = serverName.Trim();
            row.Commands = Clean(commands);
            row.UndoCommands = Clean(undo);
            row.ExpireCommands = Clean(expire);
            row.Days = Math.Clamp(days, 0, 3650);

            string? problem = null;
            if (IsEmpty(row))
            {
                if (existing != null)
                    await _rows.DeleteProductAsync(existing.Id);
            }
            else
            {
                if (row.Server.Length == 0 || row.Server.Length > 64 || row.Server.Any(c => !(char.IsLetterOrDigit(c) || c == '-')))
                    problem = _t["rankrun.error.server"];
                else if (row.Commands.Length == 0)
                    problem = _t["rankrun.error.commands"];
                if (problem != null)
                    return problem;
                await _rows.SaveAsync(row);
            }

            await SyncFieldAsync();
            return null;
        }

        public async Task ImportAsync(int productId, string server, string serverName, string commands, string undo, int days, string expire)
        {
            var existing = await ProductAsync(productId);
            var row = existing ?? new RankProduct { ProductId = productId };
            row.Server = server.Trim();
            row.ServerName = serverName.Trim();
            row.Commands = Clean(commands);
            row.UndoCommands = Clean(undo.Length == 0 ? UndoOf(commands) : undo);
            row.ExpireCommands = Clean(days > 0 && expire.Length == 0 ? row.UndoCommands : expire);
            row.Days = Math.Clamp(days, 0, 3650);
            if (IsEmpty(row))
                return;
            await _rows.SaveAsync(row);
            await SyncFieldAsync();
        }

        public async Task<int> UseServerWhereMissingAsync(string server, string serverName)
        {
            var changed = 0;
            foreach (var row in (await _rows.ProductsAsync()).Where(item => item.Server.Length == 0))
            {
                row.Server = server;
                row.ServerName = serverName;
                await _rows.SaveAsync(row);
                changed++;
            }
            return changed;
        }

        public static string UndoOf(string commands)
        {
            var lines = commands.Replace("\r", string.Empty).Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith('#'))
                .Select(line => Regex.Replace(line, @"\bparent\s+(add|set)\b", "parent remove", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .Select(line => Regex.Replace(line, @"\bpermission\s+set\s+(\S+)(\s+true)?\b", "permission unset $1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .Where(line => line.Contains("parent remove", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(line, @"\bpermission\s+unset\b", RegexOptions.IgnoreCase))
                .ToList();
            return string.Join('\n', lines);
        }

        private static string Clean(string text)
        {
            var value = text.Replace("\r", string.Empty).Trim();
            return value.Length > 10000 ? value[..10000] : value;
        }

        public async Task SyncFieldAsync()
        {
            var ids = (await _rows.ProductsAsync()).Where(item => item.Commands.Trim().Length > 0).Select(item => item.ProductId).Distinct().OrderBy(id => id).ToList();
            await _syncField(ids);
        }

        public async Task StatusChangedAsync(string orderNumber, OrderStatus status)
        {
            if (_shop() is not { } shop || await shop.FindOrderAsync(orderNumber) is not { } order)
                return;

            var created = false;
            await _gate.WaitAsync();
            try
            {
                var existing = await _rows.DeliveriesAsync(orderNumber);
                if (PaidStatuses.Contains(status) && existing.All(item => item.Kind != DeliveryKind.Grant))
                    created = await GrantAsync(shop, order);
                else if (status is OrderStatus.Refunded or OrderStatus.Cancelled)
                    created = await UndoAsync(existing);
            }
            finally
            {
                _gate.Release();
            }

            if (created)
                RunInBackground();
        }

        public Task? Background { get; private set; }

        private void RunInBackground()
            => Background = Task.Run(async () =>
            {
                try
                {
                    await RunDueAsync(CancellationToken.None);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _log($"RankRun: running deliveries failed: {ex.Message}");
                }
            });

        private async Task<bool> GrantAsync(IShop shop, ShopOrder order)
        {
            var products = (await _rows.ProductsAsync()).ToDictionary(item => item.ProductId);
            var items = (await shop.OrderItemsAsync(order.Id)).Where(item => products.TryGetValue(item.ProductId, out var rank) && rank.Commands.Length > 0).ToList();
            if (items.Count == 0)
                return false;

            var player = ((await shop.OrderFieldsAsync(order.Number)).GetValueOrDefault(PlayerKey) ?? string.Empty).Trim();
            var now = _clock();
            foreach (var item in items)
            {
                var rank = products[item.ProductId];
                var delivery = new RankDelivery
                {
                    OrderNumber = order.Number,
                    ProductId = item.ProductId,
                    ProductName = item.Name,
                    Kind = DeliveryKind.Grant,
                    Player = player.Length > 64 ? player[..64] : player,
                    Server = rank.Server,
                    Days = rank.Days,
                    Quantity = Math.Clamp(item.Quantity, 1, 100),
                    CreatedAt = now,
                    NextAt = now
                };
                if (!IsSafePlayer(player))
                {
                    delivery.Status = DeliveryStatus.Failed;
                    delivery.LastError = _t["rankrun.error.player"];
                    delivery.FinishedAt = now;
                    _log($"RankRun: order {order.Number} has no safe player name, nothing was sent.");
                }
                else
                {
                    delivery.Commands = string.Join('\n', Repeat(Render(rank.Commands, player, order.Number, item.Name, item.Quantity), item.Quantity));
                }
                await _rows.SaveAsync(delivery);
            }
            return true;
        }

        private async Task<bool> UndoAsync(IReadOnlyList<RankDelivery> existing)
        {
            var products = (await _rows.ProductsAsync()).ToDictionary(item => item.ProductId);
            var created = false;
            var now = _clock();
            foreach (var grant in existing.Where(item => item.Kind == DeliveryKind.Grant && !item.Closed))
            {
                grant.Closed = true;
                if (grant.Status == DeliveryStatus.Pending && grant.Done == 0)
                {
                    grant.Status = DeliveryStatus.Cancelled;
                    grant.FinishedAt = now;
                    await _rows.SaveAsync(grant);
                    continue;
                }

                if (grant.Status == DeliveryStatus.Pending)
                {
                    grant.Status = DeliveryStatus.Cancelled;
                    grant.FinishedAt = now;
                }
                await _rows.SaveAsync(grant);

                if (grant.Done > 0 && products.TryGetValue(grant.ProductId, out var rank) && rank.UndoCommands.Length > 0 && IsSafePlayer(grant.Player))
                {
                    await _rows.SaveAsync(Follow(grant, DeliveryKind.Undo, Repeat(Render(rank.UndoCommands, grant.Player, grant.OrderNumber, grant.ProductName, grant.Quantity), grant.Quantity), now));
                    created = true;
                }
            }
            return created;
        }

        private static RankDelivery Follow(RankDelivery grant, DeliveryKind kind, IReadOnlyList<string> lines, DateTime now) => new()
        {
            OrderNumber = grant.OrderNumber,
            ProductId = grant.ProductId,
            ProductName = grant.ProductName,
            Kind = kind,
            Player = grant.Player,
            Server = grant.Server,
            Quantity = grant.Quantity,
            Commands = string.Join('\n', lines),
            CreatedAt = now,
            NextAt = now
        };

        public async Task RunDueAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                var now = _clock();
                var all = await _rows.DeliveriesAsync();
                await ExpireAsync(all, now);
                foreach (var delivery in (await _rows.DeliveriesAsync()).Where(item => item.Status == DeliveryStatus.Pending && item.NextAt <= now).OrderBy(item => item.CreatedAt).ToList())
                    await RunAsync(delivery, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task ExpireAsync(IReadOnlyList<RankDelivery> all, DateTime now)
        {
            var products = (await _rows.ProductsAsync()).ToDictionary(item => item.ProductId);
            foreach (var grant in all.Where(item => item.Kind == DeliveryKind.Grant && item.Status == DeliveryStatus.Done && !item.Closed && item.ExpiresAt is { } at && at <= now))
            {
                grant.Closed = true;
                await _rows.SaveAsync(grant);
                if (products.TryGetValue(grant.ProductId, out var rank) && rank.ExpireCommands.Length > 0 && IsSafePlayer(grant.Player))
                {
                    await _rows.SaveAsync(Follow(grant, DeliveryKind.Expire, Repeat(Render(rank.ExpireCommands, grant.Player, grant.OrderNumber, grant.ProductName, grant.Quantity), grant.Quantity), now));
                    _log($"RankRun: the {grant.ProductName} rank of {grant.Player} on order {grant.OrderNumber} expired.");
                }
            }
        }

        private async Task RunAsync(RankDelivery delivery, CancellationToken cancellationToken)
        {
            var lines = delivery.Lines();
            delivery.Attempts++;
            while (delivery.Done < lines.Count)
            {
                var result = await _servers.SendAsync(delivery.Server, lines[delivery.Done], cancellationToken);
                if (result.Outcome == SendOutcome.Sent)
                {
                    delivery.Done++;
                    delivery.LastError = string.Empty;
                    await _rows.SaveAsync(delivery);
                    continue;
                }

                var now = _clock();
                delivery.LastError = result.Message.Length > 500 ? result.Message[..500] : result.Message;
                if (result.Outcome == SendOutcome.Fail || now - delivery.CreatedAt >= GiveUpAfter)
                {
                    delivery.Status = DeliveryStatus.Failed;
                    delivery.FinishedAt = now;
                    _log($"RankRun: {delivery.Kind} for order {delivery.OrderNumber} failed: {delivery.LastError}");
                }
                else
                {
                    delivery.NextAt = now + RetryEvery;
                }
                await _rows.SaveAsync(delivery);
                return;
            }

            var finished = _clock();
            delivery.Status = DeliveryStatus.Done;
            delivery.FinishedAt = finished;
            if (delivery.Kind == DeliveryKind.Grant && delivery.Days > 0)
                delivery.ExpiresAt = finished.AddDays(delivery.Days);
            await _rows.SaveAsync(delivery);
            _log($"RankRun: {delivery.Kind} for order {delivery.OrderNumber} ran {lines.Count} commands for {delivery.Player}.");
        }

        public async Task<bool> RunAgainAsync(int id)
        {
            await _gate.WaitAsync();
            try
            {
                if (await _rows.DeliveryAsync(id) is not { } delivery || delivery.Status == DeliveryStatus.Done || !IsSafePlayer(delivery.Player) || delivery.Commands.Length == 0)
                    return false;
                delivery.Status = DeliveryStatus.Pending;
                delivery.NextAt = _clock();
                delivery.CreatedAt = _clock();
                delivery.FinishedAt = null;
                await _rows.SaveAsync(delivery);
            }
            finally
            {
                _gate.Release();
            }
            await RunDueAsync(CancellationToken.None);
            return true;
        }

        public async Task<bool> CancelAsync(int id)
        {
            await _gate.WaitAsync();
            try
            {
                if (await _rows.DeliveryAsync(id) is not { } delivery || delivery.Status is DeliveryStatus.Done or DeliveryStatus.Cancelled)
                    return false;
                delivery.Status = DeliveryStatus.Cancelled;
                delivery.FinishedAt = _clock();
                await _rows.SaveAsync(delivery);
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<string> HtmlAsync(ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var deliveries = (await _rows.DeliveriesAsync(order.Number)).OrderBy(item => item.Id).ToList();
            if (deliveries.Count == 0)
                return string.Empty;

            static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
            var html = new StringBuilder($"<section class=\"shop-files\"><h2>{E(_t["rankrun.order.title"])}</h2><ul class=\"shop-file-list\">");
            foreach (var delivery in deliveries)
            {
                var state = delivery.Status switch
                {
                    DeliveryStatus.Done => _t.Get("rankrun.order.done." + delivery.Kind.ToString().ToLowerInvariant(), new { player = delivery.Player }),
                    DeliveryStatus.Pending => _t["rankrun.order.waiting"],
                    DeliveryStatus.Cancelled => _t["rankrun.order.cancelled"],
                    _ => _t["rankrun.order.failed"]
                };
                var until = delivery is { Kind: DeliveryKind.Grant, Status: DeliveryStatus.Done, Closed: false, ExpiresAt: { } at } ? " · " + _t.Get("rankrun.order.until", new { date = _t.Date(at, "d") }) : string.Empty;
                html.Append($"<li><strong dir=\"auto\">{E(delivery.ProductName)}</strong> <span>{E(state)}{E(until)}</span></li>");
            }
            return html.Append("</ul></section>").ToString();
        }
    }
}
