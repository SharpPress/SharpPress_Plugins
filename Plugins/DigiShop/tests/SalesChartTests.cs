using System.Globalization;
using Xunit;

namespace DigiShop.Tests
{
    public sealed class SalesChartTests
    {
        private static string Money(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static SalesDay Day(int offset, int orders, decimal revenue) => new(new DateOnly(2026, 12, 1).AddDays(offset), orders, revenue);

        private static IReadOnlyList<SalesDay> Days(int count) => Enumerable.Range(0, count).Select(index => Day(index, index % 3, index * 100m)).ToList();

        [Fact]
        public void TickStepIsOneWhenThereIsNoRevenue()
        {
            Assert.Equal(1m, SalesChart.TickStep(0m));
            Assert.Equal(1m, SalesChart.TickStep(-5m));
        }

        [Fact]
        public void TickStepPicksTheSmallestNiceStepThatFitsFourTicks()
        {
            Assert.Equal(25m, SalesChart.TickStep(100m));
            Assert.Equal(20000000m, SalesChart.TickStep(73000000m));
            Assert.Equal(0.2m, SalesChart.TickStep(0.8m));
        }

        [Fact]
        public void LeftMarginFitsTheWidestLabelWithinBounds()
        {
            Assert.Equal(52, SalesChart.LeftFor(new[] { "0", "1" }));
            Assert.Equal(130, SalesChart.LeftFor(new[] { "0", "73,000,000 IRT" }));
            Assert.Equal(150, SalesChart.LeftFor(new[] { new string('9', 40) }));
            Assert.Equal(52, SalesChart.LeftFor(Array.Empty<string>()));
        }

        [Fact]
        public void EmptySeriesDrawsTheAxisAndTitleOnly()
        {
            var svg = SalesChart.Svg(Array.Empty<SalesDay>(), Money, "Sales", "Revenue", "Orders");

            Assert.Contains("class=\"sr-chart\"", svg);
            Assert.Contains("class=\"sr-grid\"", svg);
            Assert.Contains(">Sales</text>", svg);
            Assert.DoesNotContain("sr-area", svg);
            Assert.DoesNotContain("sr-hit", svg);
        }

        [Fact]
        public void SeriesDrawsAreaLineDotsAndHoverColumns()
        {
            var days = new[] { Day(0, 2, 1500m), Day(1, 0, 0m), Day(2, 1, 500m) };

            var svg = SalesChart.Svg(days, Money, "Sales per day", "Revenue", "Orders");

            Assert.Contains("class=\"sr-area\"", svg);
            Assert.Contains("class=\"sr-line\"", svg);
            Assert.Equal(3, CountOf(svg, "class=\"sr-dot\""));
            Assert.Equal(3, CountOf(svg, "class=\"sr-hit\""));
            Assert.Contains("2026-12-01", svg);
            Assert.Contains("Orders: 2", svg);
            Assert.Contains("Revenue: 1,500", svg);
        }

        [Fact]
        public void TickLabelsScaleToTheBestDay()
        {
            var svg = SalesChart.Svg(new[] { Day(0, 2, 1500m) }, Money, "Sales", "Revenue", "Orders");

            Assert.Contains(">2,000</text>", svg);
            Assert.Contains(">1,500</text>", svg);
            Assert.Contains(">0</text>", svg);
        }

        [Fact]
        public void LongRangesDropTheDotsButKeepEveryHoverColumn()
        {
            var days = Days(60);

            var svg = SalesChart.Svg(days, Money, "Sales", "Revenue", "Orders");

            Assert.DoesNotContain("class=\"sr-dot\"", svg);
            Assert.Equal(60, CountOf(svg, "class=\"sr-hit\""));
        }

        [Fact]
        public void DotsAreKeptUpToTheLimit()
        {
            var svg = SalesChart.Svg(Days(SalesChart.DotLimit), Money, "Sales", "Revenue", "Orders");

            Assert.Equal(SalesChart.DotLimit, CountOf(svg, "class=\"sr-dot\""));
        }

        [Fact]
        public void TitleAndTooltipsAreHtmlEncoded()
        {
            var svg = SalesChart.Svg(new[] { Day(0, 1, 10m) }, Money, "<b>Sales</b>", "<i>Revenue</i>", "Orders");

            Assert.Contains("&lt;b&gt;Sales&lt;/b&gt;", svg);
            Assert.DoesNotContain("<b>Sales</b>", svg);
            Assert.Contains("&lt;i&gt;Revenue&lt;/i&gt;", svg);
            Assert.DoesNotContain("<i>Revenue</i>", svg);
        }

        [Fact]
        public void AxisLabelsShowTheFirstAndLastDayOfALongRange()
        {
            var svg = SalesChart.Svg(Days(30), Money, "Sales", "Revenue", "Orders");

            Assert.Contains(">12/01</text>", svg);
            Assert.Contains(">12/30</text>", svg);
        }

        [Fact]
        public void TooltipNamesTheDayOrdersAndRevenue()
        {
            var text = SalesChart.Tooltip(Day(0, 2, 1500m), Money, "Revenue", "Orders");

            Assert.Equal("2026-12-01 · Orders: 2 · Revenue: 1,500", text);
        }

        [Fact]
        public void LabelIndexesSpreadFiveLabelsAcrossTheRange()
        {
            Assert.Empty(SalesChart.LabelIndexes(0));
            Assert.Equal(new[] { 0 }, SalesChart.LabelIndexes(1));
            Assert.Equal(new[] { 0, 1 }, SalesChart.LabelIndexes(2));
            Assert.Equal(new[] { 0, 7, 15, 22, 29 }, SalesChart.LabelIndexes(30));
        }

        [Fact]
        public void ShortDayKeepsMonthAndDayOnly()
        {
            Assert.Equal("12/13", SalesChart.ShortDay("2026-12-13"));
            Assert.Equal("x", SalesChart.ShortDay("x"));
        }

        [Fact]
        public void BestDayIsTheHighestRevenueDay()
        {
            var days = new[] { Day(0, 1, 100m), Day(1, 3, 900m), Day(2, 1, 400m) };

            var best = Reports.BestDay(days);

            Assert.NotNull(best);
            Assert.Equal(new DateOnly(2026, 12, 2), best!.Day);
        }

        [Fact]
        public void BestDayBreaksTiesByTheEarlierDay()
        {
            var days = new[] { Day(0, 1, 300m), Day(1, 1, 300m) };

            Assert.Equal(new DateOnly(2026, 12, 1), Reports.BestDay(days)!.Day);
        }

        [Fact]
        public void BestDayIsNullWithoutRevenue()
        {
            Assert.Null(Reports.BestDay(new[] { Day(0, 0, 0m), Day(1, 0, 0m) }));
            Assert.Null(Reports.BestDay(Array.Empty<SalesDay>()));
        }

        private static int CountOf(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }
    }
}
