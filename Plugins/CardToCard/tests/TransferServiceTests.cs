using DigiShop;
using DigiShop.Payments;
using DigiShop.Tests;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace CardToCard.Tests
{
    public sealed class TransferServiceTests : IDisposable
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

        private readonly MemoryDatabase _db = new();
        private readonly FakeShop _shop = new();
        private readonly CardToCardSettings _settings = new() { CardNumber = "6037 9911 1111 1114", HolderName = "Sara" };
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "c2c-" + Guid.NewGuid().ToString("N"));
        private readonly TransferService _transfers;
        private DateTime _now = DateTime.UtcNow;

        public TransferServiceTests()
            => _transfers = new TransferService(_db, new KeyText(), () => _settings, () => _shop, _ => "<af>", _folder, () => _now);

        public void Dispose()
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, true);
        }

        private ShopOrder Order(string number = "N1")
        {
            var order = _shop.Order(number, "", OrderStatus.Pending, 0m, (1, 1, 100m));
            order.GatewayId = "card-to-card";
            order.PaidAt = null;
            order.CreatedAt = _now;
            _db.SaveAsync(order).Wait();
            return order;
        }

        private async Task<int> LatestId(string number = "N1") => (await _transfers.ForOrderAsync(number))[0].Id;

        [Theory]
        [InlineData("4111111111111111", true)]
        [InlineData("4111-1111 1111 1111", true)]
        [InlineData("۴۱۱۱۱۱۱۱۱۱۱۱۱۱۱۱", true)]
        [InlineData("4111111111111112", false)]
        [InlineData("411111", false)]
        [InlineData("", false)]
        public void OnlyAValidCardTurnsTheMethodOn(string number, bool valid)
        {
            _settings.CardNumber = number;
            Assert.Equal(valid, _transfers.Offer(new PaymentTerms(10m, 10m, "USD", true)).Available);
        }

        [Fact]
        public void OnlyRealPicturesAreAccepted()
        {
            Assert.Equal(".png", TransferService.ImageExtension(Png));
            Assert.Equal(".jpg", TransferService.ImageExtension(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
            Assert.Equal(".webp", TransferService.ImageExtension("RIFF1234WEBPVP8 "u8));
            Assert.Null(TransferService.ImageExtension("<svg onload=alert(1)>"u8));
            Assert.Null(TransferService.ImageExtension(ReadOnlySpan<byte>.Empty));
        }

        [Fact]
        public async Task AReceiptIsStoredPrivatelyAndTheOwnerIsTold()
        {
            var order = Order();
            order.Credit = 30m;
            Assert.Null(await _transfers.SendAsync(order, Png, "6037 1234", "۱۲ A"));

            var transfer = Assert.Single(await _transfers.ForOrderAsync("N1"));
            Assert.Equal(("1234", "12 A", 70m), (transfer.PayerCard, transfer.Reference, transfer.Amount));
            var (path, type) = await _transfers.ReceiptAsync(transfer.Id);
            Assert.Equal("image/png", type);
            Assert.Equal(Png, await File.ReadAllBytesAsync(path!));
            Assert.Single(_shop.OwnerMails);
            Assert.Equal("waiting", await _transfers.SendAsync(order, Png, "", ""));
        }

        [Fact]
        public async Task BadFilesAndClosedOrdersAreRefused()
        {
            var order = Order();
            Assert.Equal("noFile", await _transfers.SendAsync(order, Array.Empty<byte>(), "", ""));
            Assert.Equal("badFile", await _transfers.SendAsync(order, "<html>"u8.ToArray(), "", ""));
            Assert.Equal("tooBig", await _transfers.SendAsync(order, new byte[TransferService.MaxBytes + 1], "", ""));
            order.Status = OrderStatus.Paid;
            Assert.Equal("closed", await _transfers.SendAsync(order, Png, "", ""));
            order.Status = OrderStatus.Pending;
            order.GatewayId = "test";
            Assert.Equal("closed", await _transfers.SendAsync(order, Png, "", ""));
        }

        [Fact]
        public async Task ConfirmingPaysTheOrderOnce()
        {
            await _transfers.SendAsync(Order(), Png, "", "REF9");
            var id = await LatestId();
            Assert.Null(await _transfers.ApproveAsync(id, "admin"));
            Assert.Equal("missing", await _transfers.ApproveAsync(id, "admin"));

            Assert.Equal("REF9", Assert.Single(_shop.Payments).Result.TransactionId);
            Assert.Equal(OrderStatus.Paid, _shop.Orders["N1"].Status);
        }

        [Fact]
        public async Task ACancelledOrderCannotBeConfirmed()
        {
            await _transfers.SendAsync(Order(), Png, "", "");
            _shop.Orders["N1"].Status = OrderStatus.Cancelled;
            Assert.Equal("closed", await _transfers.ApproveAsync(await LatestId(), "admin"));
            Assert.Empty(_shop.Payments);
        }

        [Fact]
        public async Task ARejectedCustomerCanTryAgainUpToTheLimit()
        {
            var order = Order();
            for (var i = 0; i < TransferService.MaxAttempts; i++)
            {
                Assert.Null(await _transfers.SendAsync(order, Png, "", ""));
                Assert.Null(await _transfers.RejectAsync(await LatestId(), "wrong <amount>", "admin"));
            }

            Assert.Equal("tooMany", await _transfers.SendAsync(order, Png, "", ""));
            Assert.Contains("wrong &lt;amount&gt;", _shop.CustomerMails[0].Html);
        }

        [Fact]
        public async Task OnlyOrdersWithoutAWaitingReceiptExpire()
        {
            Order("OLD");
            await _transfers.SendAsync(Order("SENT"), Png, "", "");
            _now = _now.AddHours(25);
            Order("NEW");

            await _transfers.ExpireAsync();
            Assert.Empty(_shop.Payments);

            _settings.HoursToPay = 24;
            await _transfers.ExpireAsync();
            Assert.Equal(("OLD", PaymentStatus.Failed), (_shop.Payments.Single().Number, _shop.Payments[0].Result.Status));
        }

        [Fact]
        public async Task TheOrderPageFollowsTheReceipt()
        {
            var order = Order();
            var http = new DefaultHttpContext();
            Task<string> Page() => _transfers.PageHtmlAsync(http, order, Array.Empty<ShopOrderItem>());

            var form = await Page();
            Assert.Contains("6037 9911 1111 1114", form);
            Assert.Contains("multipart/form-data", form);
            await _transfers.SendAsync(order, Png, "", "");
            Assert.DoesNotContain("<form", await Page());
            await _transfers.RejectAsync(await LatestId(), "", "admin");
            Assert.Contains("cardtocard.order.rejected", await Page());
            order.Status = OrderStatus.Failed;
            Assert.Empty(await Page());
        }
    }
}
