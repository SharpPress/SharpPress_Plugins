using System.Text.Json;
using DigiShop.Tests;
using Xunit;

namespace DonationGoals.Tests
{
    public class DonationImporterTests
    {
        private readonly FakeShop _shop = new();
        private readonly DonationService _donations;

        public DonationImporterTests() => _donations = new DonationService(new MemoryDatabase(), new KeyText(), () => _shop, () => DateTime.UtcNow);

        private async Task<IReadOnlyList<string>> Import(string json)
        {
            using var document = JsonDocument.Parse(json);
            return await _donations.ImportAsync(document.RootElement);
        }

        [Fact]
        public async Task GoalsAreAddedOnceAndProblemsAreNamed()
        {
            const string content = """{"goals":[{"title":"New server","slug":"server","target":1000,"minAmount":5,"amounts":"5,10","image":"javascript:x"},{"slug":"empty"}]}""";
            Assert.Contains("title", Assert.Single(await Import(content)));
            Assert.Single(await Import(content));

            var goal = Assert.Single(_donations.Goals);
            Assert.Equal(("New server", 1000m, 5m, ""), (goal.Title, goal.Target, goal.MinAmount, goal.ImageUrl));
            Assert.True(_donations.Accepts(goal));
            Assert.Single(_shop.Catalog);
        }

        [Fact]
        public async Task ContentOfAnotherShapeIsRefused() => Assert.Single(await Import("{}"));
    }
}
