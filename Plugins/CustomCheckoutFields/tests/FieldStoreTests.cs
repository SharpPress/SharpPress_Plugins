using DigiShop.Extensions;
using Xunit;

namespace CustomCheckoutFields.Tests
{
    public sealed class MemoryRows : IFieldRows
    {
        private int _next = 1;
        public List<CheckoutFieldRow> Rows { get; } = new();
        public CheckoutBuiltIns? Built { get; private set; }

        public Task<IReadOnlyList<CheckoutFieldRow>> FieldsAsync() => Task.FromResult<IReadOnlyList<CheckoutFieldRow>>(Rows.ToList());
        public Task<CheckoutFieldRow?> FieldAsync(int id) => Task.FromResult(Rows.FirstOrDefault(row => row.Id == id));

        public Task SaveAsync(CheckoutFieldRow row)
        {
            if (row.Id == 0)
                row.Id = _next++;
            Rows.RemoveAll(existing => existing.Id == row.Id);
            Rows.Add(row);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(int id) { Rows.RemoveAll(row => row.Id == id); return Task.CompletedTask; }
        public Task<CheckoutBuiltIns?> BuiltInsAsync() => Task.FromResult(Built);
        public Task SaveAsync(CheckoutBuiltIns builtIns) { Built = builtIns; return Task.CompletedTask; }
    }

    public class FieldStoreTests
    {
        private readonly MemoryRows _rows = new();
        private FieldStore Store() => new(_rows);

        [Fact]
        public async Task Defaults_keep_the_normal_checkout()
        {
            var store = Store();
            await store.ReloadAsync();

            Assert.Equal(FieldMode.Required, store.Mode("email"));
            Assert.Equal(FieldMode.Optional, store.Mode("phone"));
            Assert.Null(store.Mode("name"));
            Assert.Empty(store.Fields);
        }

        [Fact]
        public async Task A_saved_field_reaches_the_checkout_layout()
        {
            var store = Store();
            Assert.Null(await store.SaveAsync(new CheckoutFieldRow { Key = " Username ", Label = " Minecraft username ", Required = true, MaxLength = 16, Pattern = "[A-Za-z0-9_]{3,16}" }));

            var layout = CheckoutLayout.From(new[] { store });
            var field = Assert.Single(layout.Fields);
            Assert.Equal(("username", "Minecraft username", true), (field.Key, field.Label, field.Required));
            Assert.Null(layout.Problem(new Dictionary<string, string> { ["username"] = "Steve_1" }));
            Assert.Equal("field:username", layout.Problem(new Dictionary<string, string> { ["username"] = "x" }));
        }

        [Theory]
        [InlineData("email", "E", "text", 10, "", "", "ccf.error.key")]
        [InlineData("9lives", "E", "text", 10, "", "", "ccf.error.key")]
        [InlineData("rank", "", "text", 10, "", "", "ccf.error.label")]
        [InlineData("rank", "Rank", "colour", 10, "", "", "ccf.error.type")]
        [InlineData("rank", "Rank", "text", 0, "", "", "ccf.error.maxLength")]
        [InlineData("rank", "Rank", "select", 10, "", " \n ", "ccf.error.options")]
        [InlineData("rank", "Rank", "text", 10, "([", "", "ccf.error.pattern")]
        public async Task Bad_fields_are_refused(string key, string label, string type, int max, string pattern, string options, string problem)
            => Assert.Equal(problem, await Store().SaveAsync(new CheckoutFieldRow { Key = key, Label = label, Type = type, MaxLength = max, Pattern = pattern, Options = options }));

        [Fact]
        public async Task Keys_are_unique_and_fields_are_limited()
        {
            var store = Store();
            Assert.Null(await store.SaveAsync(new CheckoutFieldRow { Key = "rank", Label = "Rank" }));
            Assert.Equal("ccf.error.keyTaken", await store.SaveAsync(new CheckoutFieldRow { Key = "rank", Label = "Again" }));

            for (var i = 1; i < FieldStore.MaxFields; i++)
                Assert.Null(await store.SaveAsync(new CheckoutFieldRow { Key = "f" + i, Label = "F" }));
            Assert.Equal("ccf.error.tooMany", await store.SaveAsync(new CheckoutFieldRow { Key = "extra", Label = "Extra" }));
        }

        [Fact]
        public async Task List_options_are_cleaned_and_off_fields_are_left_out()
        {
            var store = Store();
            await store.SaveAsync(new CheckoutFieldRow { Key = "server", Label = "Server", Type = "select", Options = " eu \n\nus\neu" });
            await store.SaveAsync(new CheckoutFieldRow { Key = "old", Label = "Old", IsActive = false });

            var field = Assert.Single(store.Fields);
            Assert.Equal(new[] { "eu", "us" }, field.Options);
            Assert.Equal(2, store.All.Count);
        }

        [Fact]
        public async Task Built_in_modes_are_saved_and_notes_cannot_be_required()
        {
            var store = Store();
            await store.SaveBuiltInsAsync(FieldMode.Hidden, FieldMode.Required, FieldMode.Required);

            Assert.Equal(FieldMode.Hidden, store.Mode("email"));
            Assert.Equal(FieldMode.Required, store.Mode("phone"));
            Assert.Equal(FieldMode.Optional, store.Mode("notes"));

            await store.SaveBuiltInsAsync((FieldMode)42, (FieldMode)42, FieldMode.Hidden);
            Assert.Equal(FieldMode.Required, store.Mode("email"));
            Assert.Equal(FieldMode.Optional, store.Mode("phone"));
            Assert.Equal(FieldMode.Hidden, store.Mode("notes"));
        }

        [Fact]
        public async Task Product_limits_are_kept_and_cleaned()
        {
            var store = Store();
            Assert.Null(await store.SaveAsync(new CheckoutFieldRow { Key = "player", Label = "Player", ProductIds = " 7, 5,x,5,-1,0" }));

            Assert.Equal("5,7", store.All.Single().ProductIds);
            Assert.Equal(new[] { 5, 7 }, store.Fields.Single().ProductIds);
            Assert.True(store.Fields.Single().AppliesTo(new[] { 7 }));
            Assert.False(store.Fields.Single().AppliesTo(new[] { 1 }));

            await store.SaveAsync(new CheckoutFieldRow { Key = "note", Label = "Note" });
            Assert.Null(store.Fields.Single(field => field.Key == "note").ProductIds);
        }

        [Fact]
        public async Task Ensure_creates_a_field_once_and_keeps_admin_changes()
        {
            var store = Store();
            var payload = new { key = "Player", label = "Minecraft username", required = true, maxLength = 16, pattern = "[A-Za-z0-9_]{3,16}", productIds = new[] { 5 } };

            Assert.Equal("player", await store.EnsureAsync(FieldRequest.From(payload)));
            var row = store.All.Single();
            Assert.Equal(("Minecraft username", true, 16, "5"), (row.Label, row.Required, row.MaxLength, row.ProductIds));

            row.Label = "Your name";
            Assert.Equal("player", await store.EnsureAsync(FieldRequest.From(payload)));
            Assert.Equal("Your name", store.All.Single().Label);

            Assert.Equal("ccf.error.key", await store.EnsureAsync(FieldRequest.From(new { key = "email", label = "x" })));
            Assert.Single(store.All);
        }

        [Fact]
        public async Task Fields_show_the_visitors_language_until_the_owner_edits_them()
        {
            var store = Store();
            var texts = new Dictionary<string, object> { ["en"] = new { label = "Minecraft username", help = "Your name" }, ["fa"] = new { label = "نام کاربری ماینکرفت", help = "نام شما" } };
            Assert.Equal("player", await store.EnsureAsync(FieldRequest.From(new { key = "player", label = "Minecraft username", help = "Your name", texts })));
            Assert.Equal(("نام کاربری ماینکرفت", "نام شما"), (store.Localized("fa").Single().Label, store.Localized("fa").Single().Help));
            Assert.Equal("Minecraft username", store.Localized("de").Single().Label);
            Assert.Equal("Minecraft username", store.Fields.Single().Label);

            var old = store.All.Single();
            old.Texts = string.Empty;
            Assert.Equal("player", await store.EnsureAsync(FieldRequest.From(new { key = "player", label = "x", texts })));
            Assert.Contains("fa", store.All.Single().Texts);

            var row = store.All.Single();
            row.Label = "Gamer tag";
            await store.SaveAsync(row);
            Assert.Equal("Gamer tag", store.Localized("fa").Single().Label);
            Assert.Equal("نام شما", store.Localized("fa").Single().Help);

            Assert.Empty(FieldStore.ParseTexts("{bad"));
            Assert.Empty(FieldStore.ParseTexts(null));
            Assert.Equal(string.Empty, FieldStore.JoinTexts(null));
            Assert.Contains("\"x\"", FieldStore.JoinTexts(new Dictionary<string, FieldText> { ["EN"] = new() { Label = " x " }, ["toolonglanguage"] = new() { Label = "y" } }).Replace(" ", string.Empty));
        }

        [Fact]
        public async Task Set_products_updates_only_existing_fields()
        {
            var store = Store();
            await store.SaveAsync(new CheckoutFieldRow { Key = "player", Label = "Player" });

            Assert.Equal("player", await store.SetProductsAsync(FieldRequest.From(new { key = "player", productIds = new[] { 9, 3 } })));
            Assert.Equal(new[] { 3, 9 }, store.Fields.Single().ProductIds);
            Assert.Equal("ccf.error.missing", await store.SetProductsAsync(FieldRequest.From(new { key = "other", productIds = new[] { 1 } })));

            await store.SetProductsAsync(FieldRequest.From(new { key = "player", productIds = Array.Empty<int>() }));
            Assert.Null(store.Fields.Single().ProductIds);
        }

        [Fact]
        public void Requests_read_json_and_nothing()
        {
            Assert.Equal(string.Empty, FieldRequest.From(null).Key);
            var element = System.Text.Json.JsonDocument.Parse("{\"Key\":\"a\",\"ProductIds\":[2]}").RootElement;
            Assert.Equal(("a", 2), (FieldRequest.From(element).Key, FieldRequest.From(element).ProductIds.Single()));
        }

        [Fact]
        public async Task Deleting_removes_the_field()
        {
            var store = Store();
            await store.SaveAsync(new CheckoutFieldRow { Key = "rank", Label = "Rank" });
            await store.DeleteAsync(store.All[0].Id);

            Assert.Empty(store.Fields);
        }
    }
}
