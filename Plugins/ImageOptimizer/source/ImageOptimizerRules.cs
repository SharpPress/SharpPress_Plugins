using System.Text.RegularExpressions;
using SkiaSharp;

namespace ImageOptimizer
{
    public static class ImageOptimizerRules
    {
        private static readonly HashSet<string> ConvertibleExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png" };

        private static readonly Regex ImageTag = new(@"<img\b(?![^>]*(?<![\w-])loading\s*=)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool CanConvert(string extension) => ConvertibleExtensions.Contains(extension);

        public static byte[]? ToWebp(byte[] source, string extension, int quality, int maxDimension)
        {
            if (!CanConvert(extension))
            {
                return null;
            }

            using var codec = SKCodec.Create(new MemoryStream(source));
            if (codec is null)
            {
                return null;
            }

            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null)
            {
                return null;
            }

            using var oriented = Orient(decoded, codec.EncodedOrigin);
            using var sized = Shrink(oriented, maxDimension);
            using var image = SKImage.FromBitmap(sized);
            using var data = image.Encode(SKEncodedImageFormat.Webp, Math.Clamp(quality, 1, 100));
            var bytes = data.ToArray();

            return bytes.Length < source.Length ? bytes : null;
        }

        public static (int Width, int Height) FitSize(int width, int height, int maxDimension)
        {
            var longest = Math.Max(width, height);
            if (maxDimension <= 0 || longest <= maxDimension)
            {
                return (width, height);
            }

            var scale = (double)maxDimension / longest;
            return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        }

        public static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
        {
            var w = (float)source.Width;
            var h = (float)source.Height;
            var (matrix, swap) = origin switch
            {
                SKEncodedOrigin.TopRight => (Map(-1, 0, w, 0, 1, 0), false),
                SKEncodedOrigin.BottomRight => (Map(-1, 0, w, 0, -1, h), false),
                SKEncodedOrigin.BottomLeft => (Map(1, 0, 0, 0, -1, h), false),
                SKEncodedOrigin.LeftTop => (Map(0, 1, 0, 1, 0, 0), true),
                SKEncodedOrigin.RightTop => (Map(0, -1, h, 1, 0, 0), true),
                SKEncodedOrigin.RightBottom => (Map(0, -1, h, -1, 0, w), true),
                SKEncodedOrigin.LeftBottom => (Map(0, 1, 0, -1, 0, w), true),
                _ => (Map(1, 0, 0, 0, 1, 0), false),
            };

            return swap
                ? Transform(source, source.Height, source.Width, matrix)
                : Transform(source, source.Width, source.Height, matrix);
        }

        public static SKBitmap Shrink(SKBitmap bitmap, int maxDimension)
        {
            var (width, height) = FitSize(bitmap.Width, bitmap.Height, maxDimension);
            if (width == bitmap.Width && height == bitmap.Height)
            {
                return Transform(bitmap, width, height, Map(1, 0, 0, 0, 1, 0));
            }

            return bitmap.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell))
                ?? throw new InvalidDataException("The image could not be resized.");
        }

        public static string AddLazyLoading(string html)
        {
            if (string.IsNullOrEmpty(html) || html.IndexOf("<img", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return html;
            }

            return ImageTag.Replace(html, match => match.Value + " loading=\"lazy\" decoding=\"async\"");
        }

        private static SKMatrix Map(float scaleX, float skewX, float transX, float skewY, float scaleY, float transY)
            => new(scaleX, skewX, transX, skewY, scaleY, transY, 0, 0, 1);

        private static SKBitmap Transform(SKBitmap source, int width, int height, SKMatrix matrix)
        {
            var result = new SKBitmap(width, height, source.ColorType, source.AlphaType);
            using var canvas = new SKCanvas(result);
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(matrix);
            canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions());
            return result;
        }
    }
}
