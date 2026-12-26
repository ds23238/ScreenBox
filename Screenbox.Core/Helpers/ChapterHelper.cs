using System;
using System.Collections.Generic;
using System.Linq;
using LibVLCSharp.Shared.Structures;
using Screenbox.Core.Models;

namespace Screenbox.Core.Helpers;

/// <summary>
/// Port of upstream Screenbox's ChapterHelper: sanitizes, sorts, clamps overlaps,
/// and computes missing durations for LibVLC / MKV chapters.
/// </summary>
public static class ChapterHelper
{
    private const long MaxSupportedMilliseconds = long.MaxValue / TimeSpan.TicksPerMillisecond;

    public static List<ChapterCue> FromVlcDescriptions(IEnumerable<ChapterDescription>? vlcChapters, TimeSpan naturalDuration)
    {
        if (vlcChapters is null)
            return [];

        List<ChapterCue> raw = [];
        int index = 0;
        foreach (ChapterDescription c in vlcChapters)
        {
            index++;
            if (c.TimeOffset < 0 || c.TimeOffset > MaxSupportedMilliseconds)
                continue;

            TimeSpan startTime = TimeSpan.FromMilliseconds(c.TimeOffset);
            TimeSpan duration = c.Duration > 0 && c.Duration <= MaxSupportedMilliseconds
                ? TimeSpan.FromMilliseconds(c.Duration)
                : TimeSpan.Zero;
            string title = string.IsNullOrWhiteSpace(c.Name) ? $"Chapter {index}" : c.Name.Trim();

            raw.Add(new ChapterCue(title, startTime, duration));
        }

        return Sanitize(raw, naturalDuration);
    }

    public static List<ChapterCue> Sanitize(IEnumerable<ChapterCue>? chapters, TimeSpan naturalDuration)
    {
        if (chapters is null)
            return [];

        List<ChapterCue> valid = chapters
            .Where(c => c.StartTime >= TimeSpan.Zero && (naturalDuration <= TimeSpan.Zero || c.StartTime < naturalDuration))
            .OrderBy(c => c.StartTime)
            .ToList();

        List<ChapterCue> sanitized = new(valid.Count);
        for (int i = 0; i < valid.Count; i++)
        {
            ChapterCue current = valid[i];
            TimeSpan startTime = current.StartTime;
            TimeSpan duration = current.Duration;

            TimeSpan? maxAllowed = i + 1 < valid.Count
                ? valid[i + 1].StartTime - startTime
                : naturalDuration > TimeSpan.Zero
                    ? naturalDuration - startTime
                    : null;

            if (duration <= TimeSpan.Zero)
            {
                duration = maxAllowed ?? TimeSpan.Zero;
            }
            else if (maxAllowed.HasValue && duration > maxAllowed.Value)
            {
                duration = maxAllowed.Value;
            }

            string title = string.IsNullOrWhiteSpace(current.Title) ? $"Chapter {i + 1}" : current.Title.Trim();
            sanitized.Add(new ChapterCue(title, startTime, duration));
        }

        return sanitized;
    }
}
