using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace NetworkSwitcherWidget
{
    public sealed class Localization
    {
        public string Code { get; private set; } = "en";
        public string NativeName { get; private set; } = "English";
        public bool IsRtl { get; private set; }

        private Dictionary<string, string> _strings = new();

        public string this[string key] =>
            _strings.TryGetValue(key, out var v) ? v : key;

        public string Get(string key) => this[key];

        public string Format(string key, params object[] args)
        {
            string template = this[key];
            try { return string.Format(template, args); }
            catch { return template; }
        }

        public void Set(string code)
        {
            var file = $"NetworkSwitcherWidget.Localization.{code}.json";
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file);
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream);
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
                    if (dict is not null && dict.Count > 0)
                    {
                        _strings = dict;
                        Code = code;
                        NativeName = Available.FirstOrDefault(a => a.Code == code)?.NativeName ?? code;
                        IsRtl = CultureInfo.GetCultureInfo(code).TextInfo.IsRightToLeft;
                        return;
                    }
                }
            }
            catch { }
        }

        public static readonly LanguageOption[] Available =
        {
            new("en", "English"),
            new("ar", "العربية"),
            new("fr", "Français"),
            new("de", "Deutsch")
        };
    }

    public sealed record LanguageOption(string Code, string NativeName);

    public static class Loc
    {
        private static readonly Localization _current = new();
        static Loc() => _current.Set("en");

        public static Localization Current => _current;
        public static string Code => _current.Code;
        public static bool IsRtl => _current.IsRtl;
        public static LanguageOption[] Available => Localization.Available;

        public static string Get(string key) => _current.Get(key);
        public static string Format(string key, params object[] args) => _current.Format(key, args);

        public static void Set(string code) => _current.Set(code);

        public static LanguageOption ByCode(string? code) =>
            Available.FirstOrDefault(a => a.Code == code) ?? Available[0];
    }
}