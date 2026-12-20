using System.Text.RegularExpressions;
using ImageMagick;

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

            MagickImage image;
            try
            {
                var info = new MagickImageInfo(source);
                if (info.Format is not (MagickFormat.Jpeg or MagickFormat.Jpg or MagickFormat.Png or MagickFormat.Png8 or MagickFormat.Png24 or MagickFormat.Png32 or MagickFormat.Png48 or MagickFormat.Png64))
                {
                    return null;
                }

                image = new MagickImage(source, new MagickReadSettings { Format = info.Format });
            }
            catch (MagickException)
            {
                return null;
            }

            using (image)
            {
                Orient(image);
                Shrink(image, maxDimension);
                image.Quality = (uint)Math.Clamp(quality, 1, 100);
                var bytes = image.ToByteArray(MagickFormat.WebP);

                return bytes.Length < source.Length ? bytes : null;
            }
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

        public static void Orient(MagickImage image) => image.AutoOrient();

        public static void Shrink(MagickImage image, int maxDimension)
        {
            var (width, height) = FitSize((int)image.Width, (int)image.Height, maxDimension);
            if (width != image.Width || height != image.Height)
            {
                image.FilterType = FilterType.Mitchell;
                image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
            }
        }

        public static string AddLazyLoading(string html)
        {
            if (string.IsNullOrEmpty(html) || html.IndexOf("<img", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return html;
            }

            return ImageTag.Replace(html, match => match.Value + " loading=\"lazy\" decoding=\"async\"");
        }
    }
}
