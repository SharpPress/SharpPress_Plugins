using System.Globalization;
using System.Net;
using System.Text;

namespace Pulse
{
    public static class PulseChart
    {
        public const int Width = 720;
        public const int Height = 280;
        private const int Left = 52;
        private const int Right = 22;
        private const int Top = 24;
        private const int Bottom = 46;

        public static int TickStep(int peak) => Math.Max(1, (int)Math.Ceiling(Math.Max(0, peak) / 4.0));

        public static string Svg(IReadOnlyList<(string Day, int Views, int Visitors)> days, Func<int, string> number, string title, string viewsLabel, string visitorsLabel, bool showVisitors)
        {
            var encodedTitle = WebUtility.HtmlEncode(title);
            var plotWidth = Width - Left - Right;
            var plotHeight = Height - Top - Bottom;
            var peak = days.Count == 0 ? 0 : days.Max(day => Math.Max(day.Views, showVisitors ? day.Visitors : 0));
            var step = TickStep(peak);
            var ceiling = step * 4;
            var count = days.Count;

            double X(int index) => count <= 1 ? Left + plotWidth / 2.0 : Left + plotWidth * index / (double)(count - 1);
            double Y(double value) => Top + plotHeight - plotHeight * value / ceiling;

            var svg = new StringBuilder();
            svg.Append("<svg class=\"pl-chart\" viewBox=\"0 0 ").Append(Width).Append(' ').Append(Height)
               .Append("\" role=\"img\" aria-label=\"").Append(encodedTitle).Append("\">");
            svg.Append("<title>").Append(encodedTitle).Append("</title>");

            for (var tick = 0; tick <= 4; tick++)
            {
                var value = step * tick;
                var y = Y(value);
                svg.Append("<line class=\"pl-grid\" x1=\"").Append(Left).Append("\" x2=\"").Append(Width - Right)
                   .Append("\" y1=\"").Append(F(y)).Append("\" y2=\"").Append(F(y)).Append("\"/>");
                svg.Append("<text class=\"pl-axis\" x=\"").Append(Left - 12).Append("\" y=\"").Append(F(y + 7))
                   .Append("\" text-anchor=\"end\">").Append(WebUtility.HtmlEncode(number(value))).Append("</text>");
            }

            if (count == 0)
            {
                svg.Append("<text class=\"pl-axis\" x=\"").Append(Width / 2).Append("\" y=\"").Append(Height / 2)
                   .Append("\" text-anchor=\"middle\">").Append(WebUtility.HtmlEncode(title)).Append("</text></svg>");
                return svg.ToString();
            }

            var views = days.Select((day, index) => (X: X(index), Y: Y(day.Views))).ToList();
            var baseline = Y(0);
            var area = new StringBuilder();
            area.Append('M').Append(F(views[0].X)).Append(' ').Append(F(baseline));
            foreach (var point in views)
                area.Append(" L").Append(F(point.X)).Append(' ').Append(F(point.Y));
            area.Append(" L").Append(F(views[^1].X)).Append(' ').Append(F(baseline)).Append(" Z");
            svg.Append("<path class=\"pl-area\" d=\"").Append(area).Append("\"/>");
            svg.Append("<polyline class=\"pl-line\" fill=\"none\" points=\"")
               .Append(string.Join(' ', views.Select(point => F(point.X) + "," + F(point.Y)))).Append("\"/>");

            if (showVisitors)
            {
                var visitorPoints = days.Select((day, index) => F(X(index)) + "," + F(Y(day.Visitors)));
                svg.Append("<polyline class=\"pl-visitors\" fill=\"none\" points=\"").Append(string.Join(' ', visitorPoints)).Append("\"><title>")
                   .Append(WebUtility.HtmlEncode(visitorsLabel)).Append("</title></polyline>");
            }

            for (var index = 0; index < count; index++)
            {
                var day = days[index];
                svg.Append("<circle class=\"pl-dot\" cx=\"").Append(F(X(index))).Append("\" cy=\"").Append(F(Y(day.Views))).Append("\" r=\"4\">")
                   .Append("<title>").Append(WebUtility.HtmlEncode(day.Day + " · " + viewsLabel + ": " + number(day.Views))).Append("</title></circle>");
            }

            foreach (var index in LabelIndexes(count))
            {
                var anchor = index == 0 ? "start" : index == count - 1 ? "end" : "middle";
                svg.Append("<text class=\"pl-axis\" x=\"").Append(F(X(index))).Append("\" y=\"").Append(Height - 14)
                   .Append("\" text-anchor=\"").Append(anchor).Append("\">").Append(WebUtility.HtmlEncode(ShortDay(days[index].Day))).Append("</text>");
            }

            svg.Append("</svg>");
            return svg.ToString();
        }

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
