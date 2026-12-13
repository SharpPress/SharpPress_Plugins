using System.Globalization;
using System.Net;
using System.Text;

namespace DigiShop
{
    public static class SalesChart
    {
        public const int Width = 720;
        public const int Height = 280;
        public const int Right = 22;
        public const int Top = 24;
        public const int Bottom = 46;
        public const int DotLimit = 45;
        public const int MinLeft = 52;
        public const int MaxLeft = 150;
        public const int Ticks = 4;

        public static decimal TickStep(decimal peak)
        {
            var raw = Math.Max(0m, peak) / Ticks;
            if (raw <= 0m)
                return 1m;

            var basePower = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)raw)));
            foreach (var factor in new[] { 1m, 2m, 2.5m, 5m, 10m })
            {
                var candidate = basePower * factor;
                if (candidate >= raw)
                    return candidate;
            }

            return basePower * 10m;
        }

        public static int LeftFor(IEnumerable<string> labels)
        {
            var longest = labels.Select(label => label.Length).DefaultIfEmpty(0).Max();
            return Math.Clamp(longest * 8 + 18, MinLeft, MaxLeft);
        }

        public static string Svg(IReadOnlyList<SalesDay> days, Func<decimal, string> money, string title, string revenueLabel, string ordersLabel)
        {
            var encodedTitle = WebUtility.HtmlEncode(title);
            var peak = days.Count == 0 ? 0m : days.Max(day => day.Revenue);
            var step = TickStep(peak);
            var ceiling = step * Ticks;
            var tickValues = Enumerable.Range(0, Ticks + 1).Select(tick => step * tick).ToList();
            var tickLabels = tickValues.Select(money).ToList();
            var left = LeftFor(tickLabels);
            var plotWidth = Width - left - Right;
            var plotHeight = Height - Top - Bottom;
            var count = days.Count;

            double X(int index) => count <= 1 ? left + plotWidth / 2.0 : left + plotWidth * index / (double)(count - 1);
            double Y(decimal value) => Top + plotHeight - plotHeight * (double)(value / ceiling);

            var svg = new StringBuilder();
            svg.Append("<svg class=\"sr-chart\" viewBox=\"0 0 ").Append(Width).Append(' ').Append(Height)
               .Append("\" role=\"img\" aria-label=\"").Append(encodedTitle).Append("\">");
            svg.Append("<title>").Append(encodedTitle).Append("</title>");

            for (var tick = 0; tick < tickValues.Count; tick++)
            {
                var y = Y(tickValues[tick]);
                svg.Append("<line class=\"sr-grid\" x1=\"").Append(left).Append("\" x2=\"").Append(Width - Right)
                   .Append("\" y1=\"").Append(F(y)).Append("\" y2=\"").Append(F(y)).Append("\"/>");
                svg.Append("<text class=\"sr-axis\" x=\"").Append(left - 12).Append("\" y=\"").Append(F(y + 7))
                   .Append("\" text-anchor=\"end\">").Append(WebUtility.HtmlEncode(tickLabels[tick])).Append("</text>");
            }

            if (count == 0)
            {
                svg.Append("<text class=\"sr-axis\" x=\"").Append(Width / 2).Append("\" y=\"").Append(Height / 2)
                   .Append("\" text-anchor=\"middle\">").Append(encodedTitle).Append("</text></svg>");
                return svg.ToString();
            }

            var points = days.Select((day, index) => (X: X(index), Y: Y(day.Revenue))).ToList();
            var baseline = Y(0m);
            var area = new StringBuilder();
            area.Append('M').Append(F(points[0].X)).Append(' ').Append(F(baseline));
            foreach (var point in points)
                area.Append(" L").Append(F(point.X)).Append(' ').Append(F(point.Y));
            area.Append(" L").Append(F(points[^1].X)).Append(' ').Append(F(baseline)).Append(" Z");
            svg.Append("<path class=\"sr-area\" d=\"").Append(area).Append("\"/>");
            svg.Append("<polyline class=\"sr-line\" fill=\"none\" points=\"")
               .Append(string.Join(' ', points.Select(point => F(point.X) + "," + F(point.Y)))).Append("\"/>");

            if (count <= DotLimit)
            {
                foreach (var point in points)
                    svg.Append("<circle class=\"sr-dot\" cx=\"").Append(F(point.X)).Append("\" cy=\"").Append(F(point.Y)).Append("\" r=\"4\"/>");
            }

            var column = Math.Max(4d, plotWidth / (double)count);
            for (var index = 0; index < count; index++)
            {
                svg.Append("<rect class=\"sr-hit\" x=\"").Append(F(X(index) - column / 2)).Append("\" y=\"").Append(Top)
                   .Append("\" width=\"").Append(F(column)).Append("\" height=\"").Append(plotHeight).Append("\"><title>")
                   .Append(WebUtility.HtmlEncode(Tooltip(days[index], money, revenueLabel, ordersLabel))).Append("</title></rect>");
            }

            foreach (var index in LabelIndexes(count))
            {
                var anchor = index == 0 ? "start" : index == count - 1 ? "end" : "middle";
                svg.Append("<text class=\"sr-axis\" x=\"").Append(F(X(index))).Append("\" y=\"").Append(Height - 14)
                   .Append("\" text-anchor=\"").Append(anchor).Append("\">")
                   .Append(WebUtility.HtmlEncode(ShortDay(days[index].Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))).Append("</text>");
            }

            svg.Append("</svg>");
            return svg.ToString();
        }

        public static string Tooltip(SalesDay day, Func<decimal, string> money, string revenueLabel, string ordersLabel)
            => day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " · " + ordersLabel + ": " + day.Orders.ToString(CultureInfo.InvariantCulture) + " · " + revenueLabel + ": " + money(day.Revenue);

        public static IReadOnlyList<int> LabelIndexes(int count)
        {
            if (count <= 0)
                return Array.Empty<int>();
            if (count == 1)
                return new[] { 0 };

            return Enumerable.Range(0, 5)
                .Select(step => (int)Math.Round(step * (count - 1) / 4.0, MidpointRounding.AwayFromZero))
                .Distinct()
                .ToList();
        }

        public static string ShortDay(string day)
            => day.Length == 10 ? day.Substring(5).Replace('-', '/') : day;

        private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
