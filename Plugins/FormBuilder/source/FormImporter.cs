using System.Text.Json;

namespace FormBuilder
{
    public static class FormImporter
    {
        public static async Task<IReadOnlyList<string>> ImportAsync(this FormService forms, JsonElement data)
        {
            if (data.ValueKind != JsonValueKind.Object)
                return new[] { "The starter content must be an object." };

            var problems = new List<string>();
            foreach (var item in Items(data, "forms"))
            {
                var form = new BuiltForm
                {
                    Title = Text(item, "title"),
                    Slug = Text(item, "slug"),
                    Intro = Text(item, "intro"),
                    ButtonText = Text(item, "button"),
                    ThanksText = Text(item, "thanks"),
                    SignedInOnly = Flag(item, "signedInOnly"),
                    OncePerUser = Flag(item, "oncePerUser")
                };
                var problem = await forms.SaveAsync(form);
                if (problem == "slugTaken")
                    continue;
                if (problem != null)
                {
                    problems.Add($"The form \"{form.Title}\" could not be added: {problem}.");
                    continue;
                }

                foreach (var entry in Items(item, "fields"))
                {
                    var field = new FormField { Label = Text(entry, "label"), Required = Flag(entry, "required"), Help = Text(entry, "help") };
                    if (Text(entry, "type") is { Length: > 0 } type)
                        field.Type = type;
                    if (entry.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array)
                        field.Options = options.EnumerateArray().Where(option => option.ValueKind == JsonValueKind.String).Select(option => option.GetString()!).ToList();
                    if (await forms.SaveFieldAsync(form.Id, field) is { } wrong)
                        problems.Add($"The field \"{field.Label}\" of \"{form.Title}\" could not be added: {wrong}.");
                }
            }

            return problems;
        }

        private static IEnumerable<JsonElement> Items(JsonElement data, string name)
            => data.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).ToList() : new List<JsonElement>();

        private static string Text(JsonElement item, string name)
            => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : string.Empty;

        private static bool Flag(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }
}
