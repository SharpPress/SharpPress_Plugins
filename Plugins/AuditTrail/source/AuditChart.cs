using System.Globalization;
using System.Net;
using System.Text;

namespace AuditTrail
{
    public static class AuditChart
    {
        public const int Width = 720;
        public const int Height = 260;
        private const int Left = 52;
        private const int Right = 16;
        private const int Top = 20;
        private const int Bottom = 44;

        public static int TickStep(int peak) => Math.Max(1, (int)Math.Ceiling(Math.Max(0, peak) / 4.0));

        public static string Svg(IReadOnlyList<(DateTime Day, int Count)> days, Func<int, string> number, string title, string countLabel)
        {
            var encodedTitle = WebUtility.HtmlEncode(title);
            var plotWidth = Width - Left - Right;
            var plotHeight = Height - Top - Bottom;
            var peak = days.Count == 0 ? 0 : days.Max(day => day.Count);
            var step = TickStep(peak);
            var ceiling = step * 4;
            var count = days.Count;
            var slot = count == 0 ? plotWidth : (double)plotWidth / count;
            var barWidth = Math.Max(4, slot * 0.6);

            double Y(double value) => Top + plotHeight - plotHeight * value / ceiling;

            var svg = new StringBuilder();
            svg.Append("<svg class=\"au-chart\" viewBox=\"0 0 ").Append(Width).Append(' ').Append(Height)
               .Append("\" role=\"img\" aria-label=\"").Append(encodedTitle).Append("\">");
            svg.Append("<title>").Append(encodedTitle).Append("</title>");

            for (var tick = 0; tick <= 4; tick++)
            {
                var y = Y(step * tick);
                svg.Append("<line class=\"au-grid\" x1=\"").Append(Left).Append("\" x2=\"").Append(Width - Right)
                   .Append("\" y1=\"").Append(F(y)).Append("\" y2=\"").Append(F(y)).Append("\"/>");
                svg.Append("<text class=\"au-axis\" x=\"").Append(Left - 10).Append("\" y=\"").Append(F(y + 7))
                   .Append("\" text-anchor=\"end\">").Append(WebUtility.HtmlEncode(number(step * tick))).Append("</text>");
            }

            for (var index = 0; index < count; index++)
            {
                var day = days[index];
                var x = Left + slot * index + (slot - barWidth) / 2;
                var y = Y(day.Count);
                var height = Top + plotHeight - y;
                svg.Append("<rect class=\"au-bar\" x=\"").Append(F(x)).Append("\" y=\"").Append(F(y))
                   .Append("\" width=\"").Append(F(barWidth)).Append("\" height=\"").Append(F(Math.Max(0, height)))
                   .Append("\" rx=\"3\"><title>").Append(WebUtility.HtmlEncode(day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " · " + countLabel + ": " + number(day.Count)))
                   .Append("</title></rect>");
            }

            if (count > 0)
            {
                foreach (var index in new[] { 0, count / 2, count - 1 }.Distinct())
                {
                    var center = Left + slot * index + slot / 2;
                    var anchor = index == 0 ? "start" : index == count - 1 ? "end" : "middle";
                    svg.Append("<text class=\"au-axis\" x=\"").Append(F(anchor == "start" ? Left : anchor == "end" ? Width - Right : center))
                       .Append("\" y=\"").Append(Height - 12).Append("\" text-anchor=\"").Append(anchor).Append("\">")
                       .Append(WebUtility.HtmlEncode(days[index].Day.ToString("MM/dd", CultureInfo.InvariantCulture))).Append("</text>");
                }
            }

            svg.Append("</svg>");
            return svg.ToString();
        }

        private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
