namespace DigiShop.Pages
{
    public static class AdminTabs
    {
        public static string Pick(string? tab, string fallback, IEnumerable<string> known)
        {
            var value = (tab ?? "").Trim().ToLowerInvariant();
            return known.Contains(value) ? value : fallback;
        }
    }
}
