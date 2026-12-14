using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using SkiaSharp;
using Xunit;

namespace ImageOptimizer.Tests
{
    public class ImageOptimizerRulesTests
    {
        [Theory]
        [InlineData(".jpg", true)]
        [InlineData(".JPEG", true)]
        [InlineData(".png", true)]
        [InlineData(".gif", false)]
        [InlineData(".webp", false)]
        [InlineData(".svg", false)]
        [InlineData("", false)]
        public void OnlyStillJpegAndPngAreConverted(string extension, bool expected)
        {
            Assert.Equal(expected, ImageOptimizerRules.CanConvert(extension));
        }

        [Fact]
        public void PhotosBecomeSmallerWebp()
        {
            var jpeg = Encode(Gradient(640, 480), SKEncodedImageFormat.Jpeg, 95);

            var webp = ImageOptimizerRules.ToWebp(jpeg, ".jpg", 80, 0);

            Assert.NotNull(webp);
            Assert.Equal("RIFF", Text(webp!, 0));
            Assert.Equal("WEBP", Text(webp!, 8));
            Assert.True(webp!.Length < jpeg.Length);
        }

        [Fact]
        public void LargeImagesAreShrunkToTheLimit()
        {
            var png = Encode(Gradient(3000, 1000), SKEncodedImageFormat.Png, 100);

            var webp = ImageOptimizerRules.ToWebp(png, ".png", 80, 1000);

            Assert.NotNull(webp);
            using var decoded = SKBitmap.Decode(webp!);
            Assert.Equal(1000, decoded.Width);
            Assert.Equal(333, decoded.Height);
        }

        [Theory]
        [InlineData(3000, 1000, 1000, 1000, 333)]
        [InlineData(300, 200, 2560, 300, 200)]
        [InlineData(100, 50, 0, 100, 50)]
        [InlineData(1, 4000, 1000, 1, 1000)]
        public void ImagesFitTheLongestSide(int width, int height, int maxDimension, int expectedWidth, int expectedHeight)
        {
            Assert.Equal((expectedWidth, expectedHeight), ImageOptimizerRules.FitSize(width, height, maxDimension));
        }

        [Fact]
        public void InvalidBytesAreLeftAlone()
        {
            Assert.Null(ImageOptimizerRules.ToWebp(new byte[] { 1, 2, 3, 4 }, ".jpg", 80, 0));
        }

        [Fact]
        public void RotatedPhotosStandUpright()
        {
            using var source = RedThenBlue();
            using var turned = ImageOptimizerRules.Orient(source, SKEncodedOrigin.RightTop);

            Assert.Equal(1, turned.Width);
            Assert.Equal(2, turned.Height);
            Assert.Equal(SKColors.Red, turned.GetPixel(0, 0));
            Assert.Equal(SKColors.Blue, turned.GetPixel(0, 1));
        }

        [Fact]
        public void UpsideDownPhotosAreFlipped()
        {
            using var source = RedThenBlue();
            using var turned = ImageOptimizerRules.Orient(source, SKEncodedOrigin.BottomRight);

            Assert.Equal(SKColors.Blue, turned.GetPixel(0, 0));
            Assert.Equal(SKColors.Red, turned.GetPixel(1, 0));
        }

        [Fact]
        public void SidewaysPhotosTurnTheOtherWay()
        {
            using var source = RedThenBlue();
            using var turned = ImageOptimizerRules.Orient(source, SKEncodedOrigin.LeftBottom);

            Assert.Equal(1, turned.Width);
            Assert.Equal(2, turned.Height);
            Assert.Equal(SKColors.Blue, turned.GetPixel(0, 0));
            Assert.Equal(SKColors.Red, turned.GetPixel(0, 1));
        }

        [Fact]
        public void ImagesGetLazyLoadingUnlessTheyHaveIt()
        {
            var html = "<p><img src=\"a.jpg\"><img loading=\"eager\" src=\"b.jpg\"></p>";

            var result = ImageOptimizerRules.AddLazyLoading(html);

            Assert.Contains("<img loading=\"lazy\" decoding=\"async\" src=\"a.jpg\">", result);
            Assert.Contains("<img loading=\"eager\" src=\"b.jpg\">", result);
        }

        [Fact]
        public void OnlyImageTagsAreChanged()
        {
            const string html = "<imgur>text</imgur>";

            Assert.Equal(html, ImageOptimizerRules.AddLazyLoading(html));
        }

        [Fact]
        public void ConvertsInsideAnIsolatedLoadContextLikeAPluginHost()
        {
            var directory = Path.GetDirectoryName(typeof(ImageOptimizerRules).Assembly.Location)!;
            var context = new IsolatedPluginContext(directory);
            try
            {
                var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "ImageOptimizer.dll"));
                var rules = assembly.GetType("ImageOptimizer.ImageOptimizerRules")!;
                var jpeg = Encode(Gradient(640, 480), SKEncodedImageFormat.Jpeg, 95);

                var webp = (byte[]?)rules.GetMethod("ToWebp")!.Invoke(null, new object[] { jpeg, ".jpg", 80, 0 });

                Assert.NotNull(webp);
                Assert.Equal("WEBP", Text(webp!, 8));
            }
            finally
            {
                context.Unload();
            }
        }

        private sealed class IsolatedPluginContext : AssemblyLoadContext
        {
            private readonly string _directory;

            public IsolatedPluginContext(string directory) : base(isCollectible: true)
            {
                _directory = directory;
            }

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                var path = Path.Combine(_directory, assemblyName.Name + ".dll");
                return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
            }

            protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
            {
                var path = Path.Combine(_directory, unmanagedDllName + ".dll");
                return File.Exists(path) ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
            }
        }

        private static SKBitmap RedThenBlue()
        {
            var bitmap = new SKBitmap(2, 1);
            bitmap.SetPixel(0, 0, SKColors.Red);
            bitmap.SetPixel(1, 0, SKColors.Blue);
            return bitmap;
        }

        private static SKBitmap Gradient(int width, int height)
        {
            var bitmap = new SKBitmap(width, height);
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    bitmap.SetPixel(x, y, new SKColor((byte)(x * 255 / width), (byte)(y * 255 / height), 128));
                }
            }

            return bitmap;
        }

        private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(format, quality);
            return data.ToArray();
        }

        private static string Text(byte[] bytes, int offset) => Encoding.ASCII.GetString(bytes, offset, 4);
    }
}
