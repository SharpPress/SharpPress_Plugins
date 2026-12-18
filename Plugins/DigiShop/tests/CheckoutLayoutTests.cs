using DigiShop.Extensions;
using Xunit;

namespace DigiShop.Tests
{
    public class CheckoutLayoutTests
    {
        private sealed class Source : ICheckoutFieldSource
        {
            public Dictionary<string, FieldMode> Modes { get; } = new();
            public List<CheckoutField> List { get; } = new();
            public FieldMode? Mode(string builtInKey) => Modes.TryGetValue(builtInKey, out var mode) ? mode : null;
            public IReadOnlyList<CheckoutField> Fields => List;
        }

        private static CheckoutForm Form(string email = "a@b.com", string phone = "", Dictionary<string, string>? extra = null)
            => new("Sara", email, phone, "", "", "", "", "", 0, "test", extra);

        [Fact]
        public void No_sources_keeps_the_old_checkout()
        {
            var layout = CheckoutLayout.From(Array.Empty<ICheckoutFieldSource>());

            Assert.Same(CheckoutLayout.Default, layout);
            Assert.Equal("digishop.checkout.emailRequired", ShopService.Validate(Form(email: ""), false, layout));
            Assert.Null(ShopService.Validate(Form(), false, layout));
        }

        [Fact]
        public void Hidden_or_optional_email_is_not_needed_but_a_typed_one_must_be_valid()
        {
            var hidden = new Source();
            hidden.Modes["email"] = FieldMode.Hidden;
            Assert.Null(ShopService.Validate(Form(email: "junk"), false, CheckoutLayout.From(new[] { hidden })));

            var optional = new Source();
            optional.Modes["email"] = FieldMode.Optional;
            var layout = CheckoutLayout.From(new[] { optional });
            Assert.Null(ShopService.Validate(Form(email: ""), false, layout));
            Assert.Equal("digishop.checkout.emailRequired", ShopService.Validate(Form(email: "junk"), false, layout));
        }

        [Fact]
        public void Required_phone_is_checked()
        {
            var source = new Source();
            source.Modes["phone"] = FieldMode.Required;

            Assert.Equal("digishop.checkout.phoneRequired", ShopService.Validate(Form(), false, CheckoutLayout.From(new[] { source })));
            Assert.Null(ShopService.Validate(Form(phone: "0912"), false, CheckoutLayout.From(new[] { source })));
        }

        [Fact]
        public void Extra_fields_are_checked_by_rule()
        {
            var source = new Source();
            source.List.Add(new CheckoutField("username", "Username", Required: true, MaxLength: 16, Pattern: "[A-Za-z0-9_]{3,16}"));
            source.List.Add(new CheckoutField("server", "Server", "select", Options: new[] { "eu", "us" }));
            var layout = CheckoutLayout.From(new[] { source });

            Assert.Equal("field:username", ShopService.Validate(Form(extra: new()), false, layout));
            Assert.Equal("field:username", ShopService.Validate(Form(extra: new() { ["username"] = "a b" }), false, layout));
            Assert.Equal("field:server", ShopService.Validate(Form(extra: new() { ["username"] = "Steve_1", ["server"] = "asia" }), false, layout));
            Assert.Null(ShopService.Validate(Form(extra: new() { ["username"] = "Steve_1", ["server"] = "eu" }), false, layout));
            Assert.Null(ShopService.Validate(Form(extra: new() { ["username"] = "Steve_1" }), false, layout));
        }

        [Fact]
        public void Bad_keys_types_and_duplicates_are_dropped()
        {
            var first = new Source();
            first.List.Add(new CheckoutField("Bad Key", "x"));
            first.List.Add(new CheckoutField("color", "Color", "colour"));
            first.List.Add(new CheckoutField("rank", "Rank", MaxLength: 5000));
            var second = new Source();
            second.List.Add(new CheckoutField("rank", "Other"));

            var layout = CheckoutLayout.From(new[] { first, second });

            var field = Assert.Single(layout.Fields);
            Assert.Equal(("rank", "Rank", 1000), (field.Key, field.Label, field.MaxLength));
        }

        [Theory]
        [InlineData("number", "12.5", true)]
        [InlineData("number", "abc", false)]
        [InlineData("email", "a@b.co", true)]
        [InlineData("email", "nope", false)]
        [InlineData("tel", "+98 912-000", true)]
        [InlineData("tel", "0912x", false)]
        [InlineData("text", "", true)]
        [InlineData("text", "toolong", false)]
        public void Accepts_checks_types(string type, string value, bool expected)
            => Assert.Equal(expected, CheckoutLayout.Accepts(new CheckoutField("k", "K", type, MaxLength: 6 + (type == "tel" ? 10 : 0)), value));

        [Fact]
        public void Product_fields_are_asked_only_for_their_products()
        {
            var source = new Source();
            source.List.Add(new CheckoutField("player", "Player", Required: true, ProductIds: new[] { 5, 7 }));
            source.List.Add(new CheckoutField("note", "Note"));
            var layout = CheckoutLayout.From(new[] { source });

            Assert.Equal(new[] { "note" }, layout.ForCart(new[] { 1, 2 }).Fields.Select(field => field.Key));
            Assert.Null(ShopService.Validate(Form(extra: new()), false, layout.ForCart(new[] { 1 })));
            var ranked = layout.ForCart(new[] { 1, 7 });
            Assert.Equal(new[] { "player", "note" }, ranked.Fields.Select(field => field.Key));
            Assert.Equal("field:player", ShopService.Validate(Form(extra: new()), false, ranked));

            var plain = CheckoutLayout.From(new[] { new Source() });
            Assert.Same(plain, plain.ForCart(new[] { 1 }));
        }

        [Fact]
        public void A_broken_pattern_refuses_instead_of_throwing()
            => Assert.False(CheckoutLayout.Accepts(new CheckoutField("k", "K", Pattern: "(["), "x"));
    }
}
