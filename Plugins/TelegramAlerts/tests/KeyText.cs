using SharpPress.Localization;

namespace DigiShop.Tests
{
    public sealed class KeyText : ITranslator
    {
        public string this[string key] => key;
        public string Get(string key, object? args = null) => key + args;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => true;
        public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.InvariantCulture;
        public bool IsRightToLeft => false;
    }
}
