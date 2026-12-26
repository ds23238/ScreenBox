using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Screenbox.Core.Enums;

namespace Screenbox.Core.Helpers;

/// <summary>
/// Format detection and file path helpers ported from upstream Screenbox without WinRT dependencies.
/// </summary>
public static class FilesHelpers
{
    public static IReadOnlyList<string> SupportedAudioFormats { get; } =
    [
        ".mp3", ".wav", ".wma", ".aac", ".mid", ".midi", ".mpa", ".ogg", ".oga",
        ".opus", ".weba", ".flac", ".m4a", ".m4b", ".wv", ".wvc", ".aiff", ".aif",
        ".aifc", ".ac3", ".ape", ".dts", ".nist", ".ra", ".spx"
    ];

    public static IReadOnlyList<string> SupportedVideoFormats { get; } =
    [
        ".avi", ".mp4", ".wmv", ".mov", ".mkv", ".flv", ".3gp", ".3g2", ".m4v",
        ".mpg", ".mpeg", ".webm", ".rm", ".rmvb", ".asf", ".wm", ".wtv", ".f4v",
        ".swf", ".vob", ".mxf", ".ogv", ".ogm", ".ts", ".mts", ".m2ts", ".m2t"
    ];

    public static IReadOnlyList<string> SupportedPlaylistFormats { get; } =
    [
        ".m3u8", ".m3u", ".pls"
    ];

    public static IReadOnlyList<string> SupportedFormats { get; } =
        SupportedVideoFormats.Concat(SupportedAudioFormats).Concat(SupportedPlaylistFormats).ToArray();

    public static IReadOnlyList<string> SupportedSubtitleFormats { get; } =
    [
        ".srt", ".vtt", ".ass", ".ssa", ".idx", ".sub"
    ];

    public static IReadOnlyList<string> SupportedImageFormats { get; } =
    [
        ".jpg", ".jpeg", ".png", ".webp", ".bmp"
    ];

    public static bool IsSupportedAudio(string extensionOrPath) =>
        SupportedAudioFormats.Contains(NormalizeExtension(extensionOrPath));

    public static bool IsSupportedVideo(string extensionOrPath) =>
        SupportedVideoFormats.Contains(NormalizeExtension(extensionOrPath));

    public static bool IsSupportedPlaylist(string extensionOrPath) =>
        SupportedPlaylistFormats.Contains(NormalizeExtension(extensionOrPath));

    public static bool IsSupported(string extensionOrPath) =>
        SupportedFormats.Contains(NormalizeExtension(extensionOrPath));

    public static bool IsSupportedSubtitle(string extensionOrPath) =>
        SupportedSubtitleFormats.Contains(NormalizeExtension(extensionOrPath));

    public static bool IsSupportedImage(string extensionOrPath) =>
        SupportedImageFormats.Contains(NormalizeExtension(extensionOrPath));

    public static MediaPlaybackType GetMediaTypeForExtension(string extensionOrPath)
    {
        if (IsSupportedVideo(extensionOrPath)) return MediaPlaybackType.Video;
        if (IsSupportedAudio(extensionOrPath)) return MediaPlaybackType.Music;
        if (IsSupportedPlaylist(extensionOrPath)) return MediaPlaybackType.Playlist;
        if (IsSupportedImage(extensionOrPath)) return MediaPlaybackType.Image;
        return MediaPlaybackType.Unknown;
    }

    public static MediaPlaybackType GetMediaTypeForLocation(string location)
    {
        if (string.IsNullOrWhiteSpace(location)) return MediaPlaybackType.Unknown;

        if (Uri.TryCreate(location, UriKind.Absolute, out Uri? uri) && !uri.IsFile)
        {
            string ext = Path.GetExtension(uri.AbsolutePath);
            var byExt = GetMediaTypeForExtension(ext);
            return byExt != MediaPlaybackType.Unknown ? byExt : MediaPlaybackType.Video;
        }

        return GetMediaTypeForExtension(location);
    }

    public static string NormalizeExtension(string extensionOrPath)
    {
        if (string.IsNullOrWhiteSpace(extensionOrPath)) return string.Empty;

        string ext = extensionOrPath.Contains('/') || extensionOrPath.Contains('\\') || extensionOrPath.LastIndexOf('.') > 0
            ? Path.GetExtension(extensionOrPath)
            : extensionOrPath;

        if (string.IsNullOrEmpty(ext)) return string.Empty;
        return ext.StartsWith('.') ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
    }

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return "0:00";
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss")
            : duration.ToString(@"m\:ss");
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} {units[unit]}" : $"{value:0.##} {units[unit]}";
    }
}
