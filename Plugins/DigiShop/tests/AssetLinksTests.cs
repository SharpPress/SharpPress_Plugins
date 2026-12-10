using SharpPress.Services;
using Xunit;

namespace DigiShop.Tests
{
    public class AssetLinksTests
    {
        [Fact]
        public void LinksCarryTheContentHashOfEachAsset()
        {
            var css = "a{}"u8.ToArray();
            var js = "b()"u8.ToArray();
            var links = Storefront.AssetLinks(css, js);
            Assert.Contains($"/digishop-assets/shop.css?v={AssetFingerprint.Of(css)}", links);
            Assert.Contains($"/digishop-assets/shop.js?v={AssetFingerprint.Of(js)}", links);
        }

        [Fact]
        public void LinksChangeWhenTheAssetContentChanges()
        {
            var css = "a{}"u8.ToArray();
            var js = "b()"u8.ToArray();
            var links = Storefront.AssetLinks(css, js);
            Assert.NotEqual(links, Storefront.AssetLinks("a{color:red}"u8.ToArray(), js));
            Assert.NotEqual(links, Storefront.AssetLinks(css, "c()"u8.ToArray()));
            Assert.Equal(links, Storefront.AssetLinks("a{}"u8.ToArray(), "b()"u8.ToArray()));
        }

        [Fact]
        public void EmbeddedShopAssetsAreVersionedByTheirBytes()
        {
            Assert.Matches("shop\\.css\\?v=[0-9a-f]{8}", Storefront.AssetsHead);
            Assert.Matches("shop\\.js\\?v=[0-9a-f]{8}", Storefront.AssetsHead);
        }
    }
}
