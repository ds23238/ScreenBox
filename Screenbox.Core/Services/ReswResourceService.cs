using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace Screenbox.Core.Services;

/// <summary>
/// Loads upstream .resw XML localization files from embedded assembly resources (with optional
/// disk override from a Strings directory) and automatic fallback to en-US, enabling all translated
/// languages from Screenbox without Windows PRI/ReswPlus tooling.
/// </summary>
public sealed class ReswResourceService : IResourceService
{
    private const string EmbeddedPrefix = "Screenbox.Strings.";
    private const string EmbeddedSuffix = ".Resources.resw";

    private readonly string? _stringsRoot;
    private readonly Assembly? _resourceAssembly;
    private readonly Dictionary<string, string> _embeddedResources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _availableLanguages = [];
    private string _currentLanguage = "en-US";

    public event EventHandler? LanguageChanged;

    public ReswResourceService(string? stringsRoot = null, Assembly? resourceAssembly = null)
    {
        _stringsRoot = stringsRoot ?? Path.Combine(AppContext.BaseDirectory, "Strings");
        _resourceAssembly = resourceAssembly ?? (stringsRoot is null ? Assembly.GetEntryAssembly() : null);

        DiscoverLanguages();
        string sysLang = DetectSystemLanguageTag();
        SetLanguage(FindBestMatch(sysLang) ?? "en-US");
    }

    public string CurrentLanguage => _currentLanguage;
    public IReadOnlyList<string> AvailableLanguages => _availableLanguages;

    public void SetLanguage(string? languageTag)
    {
        string target = string.IsNullOrWhiteSpace(languageTag)
            ? FindBestMatch(DetectSystemLanguageTag()) ?? "en-US"
            : FindBestMatch(languageTag) ?? "en-US";

        _currentLanguage = target;
        EnsureLoaded("en-US");
        EnsureLoaded(_currentLanguage);
        LanguageChanged?.Invoke(this, EventArgs.Empty);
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

    private static string DetectSystemLanguageTag()
    {
        string ui = CultureInfo.CurrentUICulture.Name;
        if (!string.IsNullOrWhiteSpace(ui))
            return ui;

        string? env = Environment.GetEnvironmentVariable("LC_ALL")
            ?? Environment.GetEnvironmentVariable("LC_MESSAGES")
            ?? Environment.GetEnvironmentVariable("LANG");
        if (!string.IsNullOrWhiteSpace(env))
        {
            string normalized = env.Split('.', '@')[0].Replace('_', '-').Trim();
            if (!string.IsNullOrWhiteSpace(normalized) &&
                !normalized.Equals("C", StringComparison.OrdinalIgnoreCase) &&
                !normalized.Equals("POSIX", StringComparison.OrdinalIgnoreCase))
            {
                return normalized;
            }
        }

        return CultureInfo.CurrentCulture.Name;
    }

    private void DiscoverLanguages()
    {
        HashSet<string> discovered = new(StringComparer.OrdinalIgnoreCase);

        if (_resourceAssembly is not null)
        {
            foreach (string resName in _resourceAssembly.GetManifestResourceNames())
            {
                if (resName.StartsWith(EmbeddedPrefix, StringComparison.OrdinalIgnoreCase) &&
                    resName.EndsWith(EmbeddedSuffix, StringComparison.OrdinalIgnoreCase) &&
                    resName.Length > EmbeddedPrefix.Length + EmbeddedSuffix.Length)
                {
                    string lang = resName.Substring(
                        EmbeddedPrefix.Length,
                        resName.Length - EmbeddedPrefix.Length - EmbeddedSuffix.Length);
                    if (!string.IsNullOrWhiteSpace(lang))
                    {
                        _embeddedResources[lang] = resName;
                        discovered.Add(lang);
                    }
                }
            }
        }

        if (!string.IsNullOrEmpty(_stringsRoot) && Directory.Exists(_stringsRoot))
        {
            foreach (string dir in Directory.EnumerateDirectories(_stringsRoot))
            {
                if (File.Exists(Path.Combine(dir, "Resources.resw")))
                {
                    discovered.Add(Path.GetFileName(dir));
                }
            }
        }

        foreach (string lang in discovered.OrderBy(l => l, StringComparer.OrdinalIgnoreCase))
        {
            _availableLanguages.Add(lang);
        }

        if (_availableLanguages.Count == 0)
        {
            _availableLanguages.Add("en-US");
        }
    }

    private string? FindBestMatch(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;

        string normalized = tag.Replace('_', '-').Trim();
        string? exact = _availableLanguages.FirstOrDefault(l => l.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        string prefix = normalized.Split('-')[0];
        return _availableLanguages.FirstOrDefault(l =>
            l.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
            l.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase));
    }

    private Dictionary<string, string> EnsureLoaded(string lang)
    {
        if (_cache.TryGetValue(lang, out var existing))
            return existing;

        Dictionary<string, string> dict = new(StringComparer.OrdinalIgnoreCase);

        bool loaded = false;
        if (!string.IsNullOrEmpty(_stringsRoot))
        {
            string path = Path.Combine(_stringsRoot, lang, "Resources.resw");
            if (File.Exists(path))
            {
                try
                {
                    ParseResw(XDocument.Load(path), dict);
                    loaded = true;
                }
                catch
                {
                    // Fall back to embedded resource or empty dict if malformed
                }
            }
        }

        if (!loaded && _resourceAssembly is not null &&
            _embeddedResources.TryGetValue(lang, out string? resName))
        {
            try
            {
                using Stream? stream = _resourceAssembly.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    ParseResw(XDocument.Load(stream), dict);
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

    private static void ParseResw(XDocument doc, Dictionary<string, string> dict)
    {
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
}
