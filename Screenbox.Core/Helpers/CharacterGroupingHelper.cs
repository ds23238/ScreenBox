using System;
using System.Globalization;

namespace Screenbox.Core.Helpers;

/// <summary>
/// Cross-platform replacement for Windows.Globalization.Collation.CharacterGroupings.
/// </summary>
public static class CharacterGroupingHelper
{
    public static string GetGroupKey(string? text, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return "#";

        culture ??= CultureInfo.CurrentCulture;
        char first = char.ToUpper(text.TrimStart()[0], culture);

        if (char.IsDigit(first)) return "#";
        if (char.IsLetter(first))
        {
            // Normalize simple Latin diacritics for clean A-Z grouping
            string normalized = first.ToString().Normalize(System.Text.NormalizationForm.FormD);
            char baseChar = normalized[0];
            if (baseChar is >= 'A' and <= 'Z')
                return baseChar.ToString();
            return "&";
        }

        return "#";
    }
}
