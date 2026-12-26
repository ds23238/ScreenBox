using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.Helpers;
using Screenbox.Core.Playback;

namespace Screenbox.Core.Services;

public sealed class SubtitleService : ISubtitleService
{
    private static readonly char[] TokenSeparators =
        [' ', '.', '_', '-', '[', ']', '(', ')', '{', '}', ',', ';', '"', '\''];

    public Task<IReadOnlyList<string>> FindSubtitlesForFileAsync(string mediaFilePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(mediaFilePath) || cancellationToken.IsCancellationRequested)
            return Task.FromResult<IReadOnlyList<string>>([]);

        return Task.Run<IReadOnlyList<string>>(() =>
        {
            string? dir = Path.GetDirectoryName(mediaFilePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return [];

            string baseName = Path.GetFileNameWithoutExtension(mediaFilePath);
            string[] mediaTokens = Tokenize(baseName);

            List<string> results = [];
            try
            {
                foreach (string candidate in Directory.EnumerateFiles(dir))
                {
                    if (!FilesHelpers.IsSupportedSubtitle(candidate))
                        continue;

                    string subBase = Path.GetFileNameWithoutExtension(candidate);
                    if (subBase.StartsWith(baseName, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(candidate);
                        continue;
                    }

                    string[] subTokens = Tokenize(subBase);
                    if (mediaTokens.Length >= 2 && mediaTokens.All(t => subTokens.Contains(t, StringComparer.OrdinalIgnoreCase)))
                    {
                        results.Add(candidate);
                    }
                }
            }
            catch
            {
                // Ignore unreadable directories
            }

            results.Sort(StringComparer.OrdinalIgnoreCase);
            return results;
        }, cancellationToken);
    }

    public int FindPreferredSubtitleIndex(IReadOnlyList<SubtitleTrack> subtitleTracks, string preferredLanguages)
    {
        if (subtitleTracks.Count == 0 || string.IsNullOrWhiteSpace(preferredLanguages))
            return -1;

        string[] prefs = preferredLanguages
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string pref in prefs)
        {
            string normalizedPref = pref.ToLowerInvariant();
            string twoLetter = TryGetTwoLetterIso(normalizedPref);

            for (int i = 0; i < subtitleTracks.Count; i++)
            {
                SubtitleTrack track = subtitleTracks[i];
                string lang = track.Language.ToLowerInvariant();
                string label = track.Label.ToLowerInvariant();

                if (lang == normalizedPref ||
                    (!string.IsNullOrEmpty(twoLetter) && lang.StartsWith(twoLetter, StringComparison.Ordinal)) ||
                    label.Contains(normalizedPref, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string[] Tokenize(string name) =>
        name.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string TryGetTwoLetterIso(string tag)
    {
        try
        {
            return CultureInfo.GetCultureInfo(tag).TwoLetterISOLanguageName.ToLowerInvariant();
        }
        catch
        {
            return tag.Length >= 2 ? tag[..2] : tag;
        }
    }
}
