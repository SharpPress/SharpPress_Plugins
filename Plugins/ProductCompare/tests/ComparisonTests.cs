using DigiShop;
using DigiShop.Extensions;
using Xunit;

namespace ProductCompare.Tests
{
    public class ComparisonTests
    {
        private static ProductInfo Info(int id, params (string Name, string Value)[] specs)
            => new(new Product { Id = id, Name = "P" + id }, "/p" + id, string.Empty, "1", "1", false, true, 1, Array.Empty<ProductVariant>(), specs.Select(spec => new ProductSpec(spec.Name, spec.Value)).ToList());

        [Theory]
        [InlineData(null, "")]
        [InlineData("3.1.3", "3.1")]
        [InlineData("1,2", "1.2")]
        [InlineData("1.x.-4.0.<b>.9", "1.9")]
        [InlineData("1.2.3.4.5", "1.2.3.4")]
        [InlineData("99999999999999", "")]
        public void OnlyRealProductNumbersAreRead(string? value, string expected)
            => Assert.Equal(expected, Comparison.Format(Comparison.Parse(value)));

        [Fact]
        public void TheFifthProductIsRefused()
        {
            Assert.Equal((true, 4), (Comparison.Toggle(new[] { 1, 2, 3, 4 }, 5).Full, Comparison.Toggle(new[] { 1, 2, 3, 4 }, 5).Ids.Count));
            Assert.Equal(new[] { 1, 3 }, Comparison.Toggle(new[] { 1, 2, 3 }, 2).Ids);
            Assert.Equal(new[] { 1, 2 }, Comparison.Toggle(new[] { 1 }, 2).Ids);
        }

        [Fact]
        public void SpecificationsLineUpByName()
        {
            var rows = Comparison.Specs(new[]
            {
                Info(1, ("Color", "Red"), ("Battery", "6 hours")),
                Info(2, ("battery ", "6 hours"), ("Weight", "1 kg"), ("Weight", "2 kg"))
            });

            Assert.Equal(new[] { "Battery", "Color", "Weight" }, rows.Select(row => row.Name));
            Assert.True(rows[0].Same);
            Assert.Equal(new[] { "Red", string.Empty }, rows[1].Values);
            Assert.False(rows[1].Same);
            Assert.Equal(new[] { string.Empty, "1 kg, 2 kg" }, rows[2].Values);
        }
    }
}
