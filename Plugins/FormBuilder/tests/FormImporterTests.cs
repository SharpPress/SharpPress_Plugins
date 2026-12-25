using System.Text.Json;
using DigiShop.Tests;
using Xunit;

namespace FormBuilder.Tests
{
    public class FormImporterTests
    {
        private readonly FormService _forms = new(new MemoryDatabase(), () => new FormBuilderSettings(), Path.GetTempPath(), () => DateTime.UtcNow);

        private async Task<IReadOnlyList<string>> Import(string json)
        {
            using var document = JsonDocument.Parse(json);
            return await _forms.ImportAsync(document.RootElement);
        }

        [Fact]
        public async Task FormsAreAddedOnceWithTheirFields()
        {
            const string content = """
                {"forms":[{"title":"Join us","slug":"join","button":"Send","oncePerUser":true,"fields":[
                  {"label":"Name","required":true},{"label":"Role","type":"radio","options":["Builder","Fighter"]},{"label":"Broken","type":"select"}]},{"slug":"empty"}]}
                """;
            Assert.Equal(2, (await Import(content)).Count);
            Assert.Single(await Import(content));

            var form = Assert.Single(_forms.Forms);
            Assert.Equal(("join", "Send", true), (form.Slug, form.ButtonText, form.OncePerUser));
            Assert.Equal(new[] { ("Name", "text", true, 0), ("Role", "radio", false, 2) }, form.FieldList().Select(field => (field.Label, field.Type, field.Required, field.Options.Count)));
        }

        [Fact]
        public async Task ContentOfAnotherShapeIsRefused() => Assert.Single(await Import("[]"));
    }
}
