using Xunit;

namespace Pulse.Tests
{
    public class PulseChartTests
    {
        private static string Plain(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static IReadOnlyList<(string Day, int Views, int Visitors)> Sample(int count)
        {
            var rows = new List<(string Day, int Views, int Visitors)>();
            for (var index = 0; index < count; index++)
                rows.Add(($"2026-03-{index + 1:00}", index * 3, index));
            return rows;
        }

        [Fact]
        public void EveryDayHasADot()
        {
            var svg = PulseChart.Svg(Sample(30), Plain, "Last 30 days", "Views", "Visitors", true);

            Assert.Equal(30, CountOccurrences(svg, "class=\"pl-dot\""));
            Assert.StartsWith("<svg", svg);
            Assert.EndsWith("</svg>", svg);
        }

        [Fact]
        public void TheAreaAndLineAreDrawn()
        {
            var svg = PulseChart.Svg(Sample(7), Plain, "Week", "Views", "Visitors", false);

            Assert.Contains("class=\"pl-area\"", svg);
            Assert.Contains("class=\"pl-line\"", svg);
        }

        [Fact]
        public void TheVisitorLineIsOmittedWhenVisitorsAreNotCounted()
        {
            Assert.DoesNotContain("pl-visitors", PulseChart.Svg(Sample(7), Plain, "Week", "Views", "Visitors", false));
            Assert.Contains("class=\"pl-visitors\"", PulseChart.Svg(Sample(7), Plain, "Week", "Views", "Visitors", true));
        }

        [Fact]
        public void TicksAreWholeNumbersAndAllDifferent()
        {
            var svg = PulseChart.Svg(Sample(30), Plain, "Month", "Views", "Visitors", false);
            var labels = ExtractTickLabels(svg);

            Assert.Equal(5, labels.Count);
            Assert.Equal(labels.Distinct().Count(), labels.Count);
            Assert.All(labels, label => Assert.DoesNotContain(".", label));
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(2, 1)]
        [InlineData(4, 1)]
        [InlineData(5, 2)]
        [InlineData(17, 5)]
        [InlineData(160, 40)]
        public void TickStepCoversThePeakInFourSteps(int peak, int expectedStep)
        {
            Assert.Equal(expectedStep, PulseChart.TickStep(peak));
            Assert.True(PulseChart.TickStep(peak) * 4 >= peak);
        }

        [Fact]
        public void LabelsAreSpreadAcrossTheRangeIncludingBothEnds()
        {
            Assert.Equal(new[] { 0, 7, 15, 22, 29 }, PulseChart.LabelIndexes(30));
            Assert.Equal(new[] { 0 }, PulseChart.LabelIndexes(1));
            Assert.Empty(PulseChart.LabelIndexes(0));
        }

        [Fact]
        public void AnEmptySeriesShowsOnlyTheFrameAndTitle()
        {
            var svg = PulseChart.Svg(Array.Empty<(string Day, int Views, int Visitors)>(), Plain, "Empty", "Views", "Visitors", true);

            Assert.Contains("<svg", svg);
            Assert.Equal(0, CountOccurrences(svg, "class=\"pl-dot\""));
        }

        [Fact]
        public void DayLabelsAreShortAndLeftToRight()
        {
            Assert.Equal("03/09", PulseChart.ShortDay("2026-03-09"));
        }

        [Fact]
        public void TitlesAreEncoded()
        {
            var svg = PulseChart.Svg(Sample(2), Plain, "<b>views</b>", "Views", "Visitors", false);

            Assert.DoesNotContain("<b>", svg);
            Assert.Contains("&lt;b&gt;", svg);
        }

        private static List<string> ExtractTickLabels(string svg)
        {
            var labels = new List<string>();
            var index = 0;
            while ((index = svg.IndexOf("text-anchor=\"end\">", index, StringComparison.Ordinal)) >= 0)
            {
                index += "text-anchor=\"end\">".Length;
                var close = svg.IndexOf('<', index);
                labels.Add(svg[index..close]);
            }

            return labels.Take(5).ToList();
        }

        private static int CountOccurrences(string text, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }
    }
}
