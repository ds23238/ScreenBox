using System;
using System.Collections.Generic;
using Screenbox.Core.Enums;

namespace Screenbox.Core.Models;

public sealed record MusicInfo
{
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string Album { get; init; } = string.Empty;
    public string AlbumArtist { get; init; } = string.Empty;
    public string Composers { get; init; } = string.Empty;
    public string Genre { get; init; } = string.Empty;
    public uint TrackNumber { get; init; }
    public uint Year { get; init; }
    public uint Bitrate { get; init; }
    public TimeSpan Duration { get; init; }
    public byte[]? CoverArt { get; init; }
}

public sealed record VideoInfo
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Producers { get; init; } = string.Empty;
    public string Writers { get; init; } = string.Empty;
    public uint Width { get; init; }
    public uint Height { get; init; }
    public uint Bitrate { get; init; }
    public uint Year { get; init; }
    public double FrameRate { get; init; }
    public TimeSpan Duration { get; init; }
    public string VideoCodec { get; init; } = string.Empty;
    public string AudioCodec { get; init; } = string.Empty;
}

public sealed record MediaInfo
{
    public MediaPlaybackType MediaType { get; init; } = MediaPlaybackType.Unknown;
    public string Title { get; init; } = string.Empty;
    public DateTimeOffset DateAdded { get; init; } = DateTimeOffset.UtcNow;
    public long FileSize { get; init; }
    public string ContainerFormat { get; init; } = string.Empty;
    public MusicInfo Music { get; init; } = new();
    public VideoInfo Video { get; init; } = new();
    public TimeSpan Duration => Music.Duration > TimeSpan.Zero ? Music.Duration : Video.Duration;
}

public sealed record ChapterCue(string Title, TimeSpan StartTime, TimeSpan Duration);

public sealed record AudioDeviceInfo(string Id, string Description, string Module = "");

public sealed record RendererInfo(string Name, string Type, string? IconUri = null, bool CanRenderVideo = true, bool CanRenderAudio = true);

public sealed record StorageItemInfo(string Path, string Name, bool IsDirectory, long Size = 0, DateTimeOffset LastModified = default)
{
    public string Extension => IsDirectory ? string.Empty : System.IO.Path.GetExtension(Name).ToLowerInvariant();
}

public sealed record LibraryFolderModel(long Id, string Path, MediaPlaybackType MediaType);

public sealed record MediaRecordModel
{
    public string Path { get; init; } = string.Empty;
    public string? Title { get; init; }
    public MediaPlaybackType MediaType { get; init; }
    public DateTimeOffset DateAdded { get; init; } = DateTimeOffset.UtcNow;
    public TimeSpan Duration { get; init; }
    public uint Year { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? AlbumArtist { get; init; }
    public string? Composers { get; init; }
    public string? Genre { get; init; }
    public uint TrackNumber { get; init; }
    public uint Bitrate { get; init; }
    public string? Subtitle { get; init; }
    public string? Producers { get; init; }
    public string? Writers { get; init; }
    public uint Width { get; init; }
    public uint Height { get; init; }
    public uint VideoBitrate { get; init; }
}

public sealed record RecentEntryModel(
    string Id,
    RecentItemKind Kind,
    string SourceId,
    string Title,
    string? Subtitle,
    string? Token,
    DateTimeOffset LastPlayed);

public sealed record PlaylistModel(string Id, string DisplayName, DateTimeOffset LastUpdated);

public sealed record PlaylistItemRecord(long Id, string PlaylistId, string Path, int SortOrder);

public sealed record PlaylistThumbnailItem(string Location, MediaPlaybackType MediaType);

public sealed record MusicLibrarySnapshot(IReadOnlyList<MediaRecordModel> Songs);

public sealed record VideosLibrarySnapshot(IReadOnlyList<MediaRecordModel> Videos, IReadOnlyList<string> Folders);

public sealed record MediaDialogRequest(string Kind, string Title, string Text, string DefaultUsername = "", bool AskStore = false);
