using System.Globalization;
using System.Text.Json;
using DigiShop.Pages;

namespace DonationGoals
{
    public static class DonationImporter
    {
        public static async Task<IReadOnlyList<string>> ImportAsync(this DonationService donations, JsonElement data)
        {
            if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("goals", out var list) || list.ValueKind != JsonValueKind.Array)
                return new[] { "The starter content must have a list of goals." };

            var problems = new List<string>();
            foreach (var item in list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object))
            {
                var image = Text(item, "image", 500);
                var goal = new DonationGoal
                {
                    Title = Text(item, "title", 160),
                    Slug = Text(item, "slug", 120),
                    Summary = Text(item, "summary", 300),
                    Description = Text(item, "description", 20000),
                    ImageUrl = ShopPageModel.IsSafeImage(image) ? image : string.Empty,
                    Target = Amount(item, "target"),
                    MinAmount = Amount(item, "minAmount"),
                    Amounts = Text(item, "amounts", 200),
                    SortOrder = donations.Goals.Count
                };
                if (await donations.SaveGoalAsync(goal) is { } problem && problem != "slugTaken")
                    problems.Add($"The goal \"{goal.Title}\" could not be added: {problem}.");
            }

            return problems;
        }

        private static string Text(JsonElement item, string name, int max)
        {
            var text = item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : string.Empty;
            return text.Length > max ? text[..max] : text;
        }

        private static decimal Amount(JsonElement item, string name)
            => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var amount) ? amount : 0m;
    }
}
