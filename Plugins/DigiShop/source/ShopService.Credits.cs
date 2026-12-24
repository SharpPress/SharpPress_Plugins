using DigiShop.Extensions;
using DigiShop.Payments;

namespace DigiShop
{
    public sealed partial class ShopService
    {
        public const string CreditGateway = "credit";
        public const string CreditProblemPrefix = "credit:";

        public IReadOnlyList<ICreditSource> CreditSources()
            => _context.Plugins.GetAll<ICreditSource>().Distinct().Where(source => CheckoutLayout.ValidKey(source.Id)).GroupBy(source => source.Id).Select(group => group.First()).ToList();

        public Task<CreditPlan> PlanCreditsAsync(string username, IReadOnlyDictionary<string, string>? inputs, decimal total)
            => CreditPlan.BuildAsync(CreditSources(), username, inputs, total, Money.Digits(Currency));

        public async Task<IReadOnlyList<ShopOrderCredit>> OrderCreditsAsync(string orderNumber)
            => (await Db.WhereAsync<ShopOrderCredit>(credit => credit.OrderNumber == orderNumber)).OrderBy(credit => credit.Id).ToList();

        private async Task<bool> ReserveCreditsAsync(string orderNumber, string username, CreditPlan plan)
        {
            var sources = CreditSources().ToDictionary(source => source.Id);
            foreach (var line in plan.Lines.Where(line => line.Amount > 0))
            {
                if (await sources[line.Id].ReserveAsync(orderNumber, username, line.Input, line.Amount) != line.Amount)
                {
                    await DropCreditsAsync(orderNumber);
                    return false;
                }

                await Db.SaveAsync(new ShopOrderCredit { OrderNumber = orderNumber, SourceId = line.Id, Label = line.ReceiptName, Input = line.Input, Amount = line.Amount, Taken = true });
            }

            return true;
        }

        private async Task DropCreditsAsync(string orderNumber)
        {
            foreach (var source in CreditSources())
                await source.ReleaseAsync(orderNumber);
            foreach (var credit in await OrderCreditsAsync(orderNumber))
                await Db.DeleteAsync<ShopOrderCredit>(credit.Id);
        }

        private async Task ReleaseCreditsAsync(string orderNumber)
        {
            var sources = CreditSources().ToDictionary(source => source.Id);
            foreach (var credit in (await OrderCreditsAsync(orderNumber)).Where(credit => credit.Taken))
            {
                if (!sources.TryGetValue(credit.SourceId, out var source))
                {
                    _context.Logger.LogWarning($"DigiShop: the balance used on {orderNumber} will be given back when the plugin for '{credit.SourceId}' runs again.");
                    continue;
                }

                try
                {
                    await source.ReleaseAsync(orderNumber);
                    credit.Taken = false;
                    await Db.SaveAsync(credit);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _context.Logger.LogError($"DigiShop: the balance used on {orderNumber} was not given back and will be tried again: {ex.Message}");
                }
            }
        }

        private async Task<bool> TakeCreditsAsync(ShopOrder order)
        {
            var released = (await OrderCreditsAsync(order.Number)).Where(credit => !credit.Taken).ToList();
            var sources = CreditSources().ToDictionary(source => source.Id);
            foreach (var credit in released)
            {
                if (!sources.TryGetValue(credit.SourceId, out var source) || await source.ReserveAsync(order.Number, order.Username, credit.Input, credit.Amount) != credit.Amount)
                {
                    _context.Logger.LogError($"DigiShop: {order.Number} needs {credit.Amount} from '{credit.Label}', which is no longer available.");
                    foreach (var taken in released.Where(taken => taken.Taken))
                    {
                        await sources[taken.SourceId].ReleaseAsync(order.Number);
                        taken.Taken = false;
                        await Db.SaveAsync(taken);
                    }
                    return false;
                }

                credit.Taken = true;
                await Db.SaveAsync(credit);
            }

            return true;
        }

        public async Task<string> AdminSectionsAsync(Microsoft.AspNetCore.Http.HttpContext http, ShopOrder order, IReadOnlyList<ShopOrderItem> items)
        {
            var html = new System.Text.StringBuilder();
            foreach (var section in _context.Plugins.GetAll<IAdminOrderSection>().Distinct())
            {
                try
                {
                    html.Append(await section.HtmlAsync(http, order, items));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _context.Logger.LogError($"DigiShop: an admin order section failed for {order.Number}: {ex.Message}");
                }
            }

            return html.ToString();
        }

        public static bool IsClosed(OrderStatus status) => status is OrderStatus.Cancelled or OrderStatus.Refunded or OrderStatus.Failed;

        public async Task CheckCreditsAsync()
        {
            foreach (var number in (await Db.WhereAsync<ShopOrderCredit>(credit => credit.Taken)).Select(credit => credit.OrderNumber).Distinct().ToList())
            {
                if (await FindOrderAsync(number) is not { } order)
                    continue;
                if (IsClosed(order.Status))
                {
                    await ReleaseCreditsAsync(number);
                    continue;
                }

                var hours = Settings.UnpaidCreditHours;
                if (order.Status != OrderStatus.Pending || hours <= 0 || DateTime.UtcNow - order.CreatedAt < TimeSpan.FromHours(hours))
                    continue;
                if (Gateways().FirstOrDefault(gateway => gateway.Id == order.GatewayId)?.WaitsForShop == true)
                    continue;
                await ApplyPaymentAsync(number, order.GatewayId, PaymentResult.Failed(_context.Translations["digishop.credit.unpaid"]));
            }
        }
    }
}
