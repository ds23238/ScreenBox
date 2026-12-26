using System;
using System.Collections.Generic;
using System.IO;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;

namespace Screenbox.Core.MediaSources;

public interface IMediaSource
{
    string Location { get; }
    string Name { get; }
    MediaPlaybackType MediaType { get; }
}

public interface IFileMediaSource : IMediaSource
{
    string Path { get; }
    string FileType { get; }
}

public interface IUriMediaSource : IMediaSource
{
    Uri Uri { get; }
}

public sealed record FileMediaSource(string Path, MediaPlaybackType MediaType) : IFileMediaSource
{
    public FileMediaSource(string path)
        : this(System.IO.Path.GetFullPath(path), FilesHelpers.GetMediaTypeForExtension(path))
    {
    }

    public string Location => Path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string FileType => System.IO.Path.GetExtension(Path).ToLowerInvariant();
}

public sealed record UriMediaSource(Uri Uri, string? DisplayName = null, MediaPlaybackType MediaType = MediaPlaybackType.Unknown)
    : IUriMediaSource
{
    public string Location => Uri.AbsoluteUri;
    public string Name => !string.IsNullOrWhiteSpace(DisplayName)
        ? DisplayName
        : GetFallbackName(Uri);

    public MediaPlaybackType MediaType { get; } = MediaType != MediaPlaybackType.Unknown
        ? MediaType
        : FilesHelpers.GetMediaTypeForLocation(Uri.AbsoluteUri);

    private static string GetFallbackName(Uri uri)
    {
        string segment = uri.Segments.Length > 0 ? uri.Segments[^1] : string.Empty;
        string decoded = Uri.UnescapeDataString(segment.TrimEnd('/'));
        return string.IsNullOrWhiteSpace(decoded) ? uri.Host : decoded;
    }
}

public interface IMediaSourceFactory
{
    IMediaSource FromPath(string path);
    IMediaSource FromUri(Uri uri, string? displayName = null);
    IMediaSource FromLocation(string location, string? displayName = null);
}

public sealed class MediaSourceFactory : IMediaSourceFactory
{
    public IMediaSource FromPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new FileMediaSource(Path.GetFullPath(path));
    }

    public IMediaSource FromUri(Uri uri, string? displayName = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.IsFile)
        {
            return new FileMediaSource(uri.LocalPath);
        }

        return new UriMediaSource(uri, displayName);
    }

    public IMediaSource FromLocation(string location, string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        if (Uri.TryCreate(location, UriKind.Absolute, out Uri? uri))
        {
            return FromUri(uri, displayName);
        }

        return FromPath(location);
    }
}

/// <summary>
/// Parses .m3u, .m3u8, and .pls playlist files into media locations.
/// </summary>
public static class M3uPlaylistParser
{
    public static IReadOnlyList<string> ParseFile(string playlistPath)
    {
        if (!File.Exists(playlistPath))
            return [];

        string baseDir = Path.GetDirectoryName(Path.GetFullPath(playlistPath)) ?? string.Empty;
        string content = File.ReadAllText(playlistPath);
        string ext = Path.GetExtension(playlistPath).ToLowerInvariant();
        return ext == ".pls"
            ? ParsePls(content, baseDir)
            : ParseM3u(content, baseDir);
    }

    public static IReadOnlyList<string> ParseM3u(string content, string? baseDirectory = null)
    {
        List<string> entries = [];
        foreach (string rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                continue;

            entries.Add(ResolveEntry(line, baseDirectory));
        }

        return entries;
    }

    public static IReadOnlyList<string> ParsePls(string content, string? baseDirectory = null)
    {
        SortedDictionary<int, string> indexed = [];
        foreach (string rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (!line.StartsWith("File", StringComparison.OrdinalIgnoreCase))
                continue;

            int eq = line.IndexOf('=');
            if (eq <= 4) continue;

            if (int.TryParse(line[4..eq], out int idx))
            {
                string value = line[(eq + 1)..].Trim();
                if (!string.IsNullOrEmpty(value))
                {
                    indexed[idx] = ResolveEntry(value, baseDirectory);
                }
            }
        }

        return [.. indexed.Values];
    }

    public static void WriteM3u(string destinationPath, IEnumerable<(string Title, TimeSpan Duration, string Location)> items)
    {
        using StreamWriter writer = new(destinationPath, false, System.Text.Encoding.UTF8);
        writer.WriteLine("#EXTM3U");
        foreach (var (title, duration, location) in items)
        {
            int seconds = duration > TimeSpan.Zero ? (int)Math.Round(duration.TotalSeconds) : -1;
            writer.WriteLine($"#EXTINF:{seconds},{title}");
            writer.WriteLine(location);
        }
    }

    private static string ResolveEntry(string entry, string? baseDirectory)
    {
        if (Uri.TryCreate(entry, UriKind.Absolute, out Uri? uri))
        {
            return uri.IsFile ? uri.LocalPath : uri.AbsoluteUri;
        }

        if (Path.IsPathRooted(entry))
            return Path.GetFullPath(entry);

        return string.IsNullOrEmpty(baseDirectory)
            ? entry
            : Path.GetFullPath(Path.Combine(baseDirectory, entry));
    }
}
