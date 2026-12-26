using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Screenbox.Core.Services;

/// <summary>
/// Loads upstream .resw XML localization files directly with automatic fallback to en-US,
/// enabling all translated languages from Screenbox without Windows PRI/ReswPlus tooling.
/// </summary>
public sealed class ReswResourceService : IResourceService
{
    private readonly string _stringsRoot;
    private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _availableLanguages = [];
    private string _currentLanguage = "en-US";

    public ReswResourceService(string? stringsRoot = null)
    {
        _stringsRoot = stringsRoot ?? Path.Combine(AppContext.BaseDirectory, "Strings");
        DiscoverLanguages();
        string sysLang = CultureInfo.CurrentUICulture.Name;
        SetLanguage(FindBestMatch(sysLang) ?? "en-US");
    }

    public string CurrentLanguage => _currentLanguage;
    public IReadOnlyList<string> AvailableLanguages => _availableLanguages;

    public void SetLanguage(string? languageTag)
    {
        string target = string.IsNullOrWhiteSpace(languageTag)
            ? FindBestMatch(CultureInfo.CurrentUICulture.Name) ?? "en-US"
            : FindBestMatch(languageTag) ?? "en-US";

        _currentLanguage = target;
        EnsureLoaded("en-US");
        EnsureLoaded(_currentLanguage);
    }

    public string GetString(string key, string? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(key))
            return fallback ?? string.Empty;

        var current = EnsureLoaded(_currentLanguage);
        if (current.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
            return value;

        var english = EnsureLoaded("en-US");
        if (english.TryGetValue(key, out string? enValue) && !string.IsNullOrEmpty(enValue))
            return enValue;

        return fallback ?? key;
    }

    private void DiscoverLanguages()
    {
        if (!Directory.Exists(_stringsRoot))
        {
            _availableLanguages.Add("en-US");
            return;
        }

        foreach (string dir in Directory.EnumerateDirectories(_stringsRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(dir, "Resources.resw")))
            {
                _availableLanguages.Add(Path.GetFileName(dir));
            }
        }

        if (_availableLanguages.Count == 0)
        {
            _availableLanguages.Add("en-US");
        }
    }

    private string? FindBestMatch(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;

        string? exact = _availableLanguages.FirstOrDefault(l => l.Equals(tag, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        string prefix = tag.Split('-')[0];
        return _availableLanguages.FirstOrDefault(l =>
            l.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
            l.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase));
    }

    private Dictionary<string, string> EnsureLoaded(string lang)
    {
        if (_cache.TryGetValue(lang, out var existing))
            return existing;

        Dictionary<string, string> dict = new(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(_stringsRoot, lang, "Resources.resw");
        if (File.Exists(path))
        {
            try
            {
                XDocument doc = XDocument.Load(path);
                foreach (XElement data in doc.Descendants("data"))
                {
                    string? name = data.Attribute("name")?.Value;
                    string? value = data.Element("value")?.Value;
                    if (!string.IsNullOrEmpty(name) && value is not null)
                    {
                        dict[name] = value;
                    }
                }
            }
            catch
            {
                // Keep empty dictionary if malformed
            }
        }

        _cache[lang] = dict;
        return dict;
    }
}
