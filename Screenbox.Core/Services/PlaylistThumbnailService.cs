using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using SkiaSharp;

namespace Screenbox.Core.Services;

/// <summary>
/// Generates full-bleed 2x2 JPEG playlist collages using SkiaSharp (MIT),
/// replacing Windows.Graphics.Imaging from upstream Screenbox.
/// </summary>
public sealed class PlaylistThumbnailService : IPlaylistThumbnailService
{
    private const int CollageSize = 400;
    private const int MaxArtworkCount = 4;
    private const int MaxScanCount = 32;
    private const int JpegQuality = 85;

    private readonly string _cacheDir;
    private readonly IMediaThumbnailService _mediaThumbnailService;
    private readonly IMediaSourceFactory _mediaSourceFactory;
    private readonly ILogger<PlaylistThumbnailService> _logger;

    public PlaylistThumbnailService(
        IAppPathsService paths,
        IMediaThumbnailService mediaThumbnailService,
        IMediaSourceFactory mediaSourceFactory,
        ILogger<PlaylistThumbnailService> logger)
        : this(paths.PlaylistThumbnailsDirectory, mediaThumbnailService, mediaSourceFactory, logger)
    {
    }

    public PlaylistThumbnailService(
        string cacheDir,
        IMediaThumbnailService mediaThumbnailService,
        IMediaSourceFactory mediaSourceFactory,
        ILogger<PlaylistThumbnailService> logger)
    {
        _cacheDir = cacheDir;
        _mediaThumbnailService = mediaThumbnailService;
        _mediaSourceFactory = mediaSourceFactory;
        _logger = logger;
    }

    public async Task<byte[]?> ReadThumbnailAsync(string playlistId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(playlistId))
            return null;

        string path = GetThumbnailPath(playlistId);
        if (!File.Exists(path))
            return null;

        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read cached playlist thumbnail '{Id}'.", playlistId);
            return null;
        }
    }

    public async Task<byte[]?> BuildAndCacheThumbnailAsync(
        string playlistId,
        IReadOnlyList<PlaylistThumbnailItem> items,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(playlistId) || items.Count == 0)
            return null;

        List<SKBitmap> bitmaps = [];
        try
        {
            int scanned = 0;
            foreach (PlaylistThumbnailItem item in items)
            {
                if (bitmaps.Count >= MaxArtworkCount || scanned >= MaxScanCount)
                    break;
                scanned++;

                cancellationToken.ThrowIfCancellationRequested();
                IMediaSource source = _mediaSourceFactory.FromLocation(item.Location);
                byte[]? bytes = await _mediaThumbnailService.GetThumbnailBytesAsync(source, 256, cancellationToken);
                if (bytes is not { Length: > 0 })
                    continue;

                SKBitmap? decoded = SKBitmap.Decode(bytes);
                if (decoded is not null && decoded.Width > 0 && decoded.Height > 0)
                {
                    bitmaps.Add(decoded);
                }
                else
                {
                    decoded?.Dispose();
                }
            }

            if (bitmaps.Count == 0)
                return null;

            byte[] jpeg = ComposeCollageJpeg(bitmaps);
            Directory.CreateDirectory(_cacheDir);
            string dest = GetThumbnailPath(playlistId);
            string temp = dest + $".{Environment.ProcessId}.tmp";
            await File.WriteAllBytesAsync(temp, jpeg, cancellationToken);
            File.Move(temp, dest, overwrite: true);
            return jpeg;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to build playlist thumbnail collage for '{Id}'.", playlistId);
            return null;
        }
        finally
        {
            foreach (SKBitmap bmp in bitmaps)
                bmp.Dispose();
        }
    }

    public Task DeleteThumbnailAsync(string playlistId)
    {
        if (!string.IsNullOrWhiteSpace(playlistId))
        {
            string path = GetThumbnailPath(playlistId);
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
        return Task.CompletedTask;
    }

    private string GetThumbnailPath(string playlistId) => Path.Combine(_cacheDir, $"{playlistId}.jpg");

    private static byte[] ComposeCollageJpeg(IReadOnlyList<SKBitmap> bitmaps)
    {
        using SKSurface surface = SKSurface.Create(new SKImageInfo(CollageSize, CollageSize, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(new SKColor(32, 32, 32));

        using SKPaint paint = new() { IsAntialias = true };

        SKRect[] slots = bitmaps.Count switch
        {
            1 => [new SKRect(0, 0, CollageSize, CollageSize)],
            2 => [new SKRect(0, 0, CollageSize / 2f, CollageSize), new SKRect(CollageSize / 2f, 0, CollageSize, CollageSize)],
            3 => [
                new SKRect(0, 0, CollageSize / 2f, CollageSize),
                new SKRect(CollageSize / 2f, 0, CollageSize, CollageSize / 2f),
                new SKRect(CollageSize / 2f, CollageSize / 2f, CollageSize, CollageSize)
            ],
            _ => [
                new SKRect(0, 0, CollageSize / 2f, CollageSize / 2f),
                new SKRect(CollageSize / 2f, 0, CollageSize, CollageSize / 2f),
                new SKRect(0, CollageSize / 2f, CollageSize / 2f, CollageSize),
                new SKRect(CollageSize / 2f, CollageSize / 2f, CollageSize, CollageSize)
            ]
        };

        for (int i = 0; i < slots.Length && i < bitmaps.Count; i++)
        {
            DrawCenterCropped(canvas, bitmaps[i], slots[i], paint);
        }

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return data.ToArray();
    }

    private static void DrawCenterCropped(SKCanvas canvas, SKBitmap bitmap, SKRect dest, SKPaint paint)
    {
        float srcAspect = (float)bitmap.Width / bitmap.Height;
        float dstAspect = dest.Width / dest.Height;

        SKRect src;
        if (srcAspect > dstAspect)
        {
            float cropW = bitmap.Height * dstAspect;
            float left = (bitmap.Width - cropW) / 2f;
            src = new SKRect(left, 0, left + cropW, bitmap.Height);
        }
        else
        {
            float cropH = bitmap.Width / dstAspect;
            float top = (bitmap.Height - cropH) / 2f;
            src = new SKRect(0, top, bitmap.Width, top + cropH);
        }

        canvas.DrawBitmap(bitmap, src, dest, paint);
    }
}
