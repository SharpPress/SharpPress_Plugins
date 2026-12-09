using DigiShop.Pages;
using Xunit;

namespace DigiShop.Tests
{
    public class AdminTests
    {
        [Theory]
        [InlineData(null, "categories")]
        [InlineData("coupons", "coupons")]
        [InlineData(" TAXES ", "taxes")]
        [InlineData("products", "categories")]
        public void SetupTabsOnlyAcceptKnownNames(string? tab, string expected)
            => Assert.Equal(expected, AdminTabs.Pick(tab, "categories", AdminSetupModel.Tabs));

        [Theory]
        [InlineData("variants", "variants")]
        [InlineData("Gallery", "gallery")]
        [InlineData("../etc", "details")]
        public void ProductTabsOnlyAcceptKnownNames(string? tab, string expected)
            => Assert.Equal(expected, AdminTabs.Pick(tab, "details", AdminProductsModel.ProductTabs));

        [Theory]
        [InlineData("status", "status")]
        [InlineData("items", "items")]
        [InlineData(null, "details")]
        public void OrderTabsOnlyAcceptKnownNames(string? tab, string expected)
            => Assert.Equal(expected, AdminTabs.Pick(tab, "details", AdminOrdersModel.OrderTabs));

        [Fact]
        public void CategoryParentsCannotFormALoop()
        {
            var all = new List<ShopCategory>
            {
                new() { Id = 1, Name = "Phones" },
                new() { Id = 2, Name = "Android", ParentId = 1 },
                new() { Id = 3, Name = "Cases", ParentId = 2 },
                new() { Id = 4, Name = "Books" }
            };

            Assert.True(AdminSetupModel.DescendsFrom(all[2], 1, all));
            Assert.True(AdminSetupModel.DescendsFrom(all[0], 1, all));
            Assert.False(AdminSetupModel.DescendsFrom(all[3], 1, all));
            Assert.False(AdminSetupModel.DescendsFrom(all[0], 3, all));
        }

        [Fact]
        public void BrokenParentChainsStop()
        {
            var all = new List<ShopCategory>
            {
                new() { Id = 1, ParentId = 2 },
                new() { Id = 2, ParentId = 1 }
            };

            Assert.False(AdminSetupModel.DescendsFrom(all[0], 9, all));
        }

        [Fact]
        public void DateValuesFitTheDateTimeInput()
        {
            Assert.Equal("2026-12-09T14:30", ShopPageModel.DateValue(new DateTime(2026, 12, 9, 14, 30, 45, DateTimeKind.Utc)));
            Assert.Equal(string.Empty, ShopPageModel.DateValue(null));
        }
    }
}
