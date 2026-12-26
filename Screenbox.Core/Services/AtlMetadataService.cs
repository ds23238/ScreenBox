using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ATL;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;

namespace Screenbox.Core.Services;

/// <summary>
/// GPL-3.0-compatible metadata reader using ATL.NET (MIT) instead of LGPL-2.1-only TagLibSharp.
/// </summary>
public sealed class AtlMetadataService : ISourceMetadataService
{
    private readonly ILogger<AtlMetadataService> _logger;

    public AtlMetadataService(ILogger<AtlMetadataService> logger)
    {
        _logger = logger;
    }

    public Task<MediaInfo?> GetMediaInfoAsync(IMediaSource source, CancellationToken cancellationToken = default)
    {
        if (source is not IFileMediaSource fileSource || !File.Exists(fileSource.Path))
            return Task.FromResult<MediaInfo?>(null);

        return Task.Run<MediaInfo?>(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileInfo fi = new(fileSource.Path);
                if (fi.Length == 0)
                    return null;
                MediaPlaybackType mediaType = FilesHelpers.GetMediaTypeForExtension(fileSource.FileType);

                Track track = new(fileSource.Path);
                string fallbackTitle = Path.GetFileNameWithoutExtension(fileSource.Path);
                string title = string.IsNullOrWhiteSpace(track.Title) ? fallbackTitle : track.Title.Trim();
                TimeSpan duration = track.DurationMs > 0
                    ? TimeSpan.FromMilliseconds(track.DurationMs)
                    : TimeSpan.FromSeconds(Math.Max(0, track.Duration));

                byte[]? cover = track.EmbeddedPictures?.FirstOrDefault()?.PictureData;

                return new MediaInfo
                {
                    MediaType = mediaType,
                    Title = title,
                    DateAdded = fi.CreationTimeUtc,
                    FileSize = fi.Length,
                    ContainerFormat = fileSource.FileType.TrimStart('.').ToUpperInvariant(),
                    Music = new MusicInfo
                    {
                        Title = title,
                        Artist = track.Artist?.Trim() ?? string.Empty,
                        Album = track.Album?.Trim() ?? string.Empty,
                        AlbumArtist = track.AlbumArtist?.Trim() ?? string.Empty,
                        Composers = track.Composer?.Trim() ?? string.Empty,
                        Genre = track.Genre?.Trim() ?? string.Empty,
                        TrackNumber = (uint)Math.Max(0, track.TrackNumber ?? 0),
                        Year = (uint)Math.Max(0, track.Year ?? 0),
                        Bitrate = (uint)Math.Max(0, track.Bitrate),
                        Duration = duration,
                        CoverArt = cover
                    },
                    Video = new VideoInfo
                    {
                        Title = title,
                        Duration = duration,
                        Year = (uint)Math.Max(0, track.Year ?? 0),
                        Bitrate = (uint)Math.Max(0, track.Bitrate)
                    }
                };
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ATL metadata read failed for '{Path}'.", fileSource.Path);
                return null;
            }
        }, cancellationToken);
    }

    public async Task<(string? Artist, TimeSpan Duration)> GetSummaryPropertiesAsync(
        IMediaSource source,
        CancellationToken cancellationToken = default)
    {
        MediaInfo? info = await GetMediaInfoAsync(source, cancellationToken);
        if (info is null)
            return (null, TimeSpan.Zero);

        string? artist = string.IsNullOrWhiteSpace(info.Music.Artist) ? null : info.Music.Artist;
        return (artist, info.Duration);
    }
}
