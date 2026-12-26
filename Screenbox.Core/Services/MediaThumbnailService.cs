using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ATL;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;

namespace Screenbox.Core.Services;

/// <summary>
/// Cross-platform media thumbnail extractor:
/// 1. Embedded artwork via ATL.NET (incl. FLAC METADATA_BLOCK_PICTURE) for audio files
/// 2. ffmpeg embedded-picture extraction fallback for audio files
/// 3. Case-insensitive folder cover images (cover.jpg, folder.jpg, front.jpg, etc.)
/// 4. Video frame extraction via ffmpeg (if installed) cached atomically on disk
/// </summary>
public sealed class MediaThumbnailService : IMediaThumbnailService
{
    private static readonly HashSet<string> CoverFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cover.jpg", "cover.jpeg", "cover.png",
        "folder.jpg", "folder.jpeg", "folder.png",
        "front.jpg", "front.jpeg", "front.png",
        "album.jpg", "album.png",
        "albumart.jpg", "artwork.jpg", "artwork.png"
    };

    private readonly string _cacheDir;
    private readonly ILogger<MediaThumbnailService> _logger;
    private readonly Lazy<bool> _hasFfmpeg;

    public MediaThumbnailService(IAppPathsService paths, ILogger<MediaThumbnailService> logger)
        : this(paths.ThumbnailsDirectory, logger)
    {
    }

    public MediaThumbnailService(string cacheDir, ILogger<MediaThumbnailService> logger)
    {
        _cacheDir = cacheDir;
        _logger = logger;
        _hasFfmpeg = new Lazy<bool>(DetectFfmpeg);
    }

    public async Task<byte[]?> GetThumbnailBytesAsync(IMediaSource source, int requestedSize = 512, CancellationToken cancellationToken = default)
    {
        string? path = await GetThumbnailPathAsync(source, requestedSize, cancellationToken);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;

        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read cached thumbnail '{Path}'.", path);
            return null;
        }
    }

    public Task<string?> GetThumbnailPathAsync(IMediaSource source, int requestedSize = 512, CancellationToken cancellationToken = default)
    {
        if (source is not IFileMediaSource fileSource || !File.Exists(fileSource.Path))
            return Task.FromResult<string?>(null);

        return Task.Run<string?>(() =>
        {
            try
            {
                Directory.CreateDirectory(_cacheDir);
                string cacheFile = GetCacheFilePath(fileSource.Path);
                if (File.Exists(cacheFile) && new FileInfo(cacheFile).Length > 0)
                    return cacheFile;

                cancellationToken.ThrowIfCancellationRequested();

                if (FilesHelpers.IsSupportedAudio(fileSource.FileType))
                {
                    if (new FileInfo(fileSource.Path).Length == 0)
                        return FindFolderCover(fileSource.Path);

                    Track track = new(fileSource.Path);
                    byte[]? cover = AtlMetadataService.ExtractEmbeddedCover(track);
                    if (cover is { Length: > 0 })
                    {
                        WriteAtomic(cacheFile, cover);
                        return cacheFile;
                    }

                    if (_hasFfmpeg.Value && TryExtractAudioCoverWithFfmpeg(fileSource.Path, cacheFile))
                        return cacheFile;

                    string? folderCover = FindFolderCover(fileSource.Path);
                    if (folderCover is not null)
                        return folderCover;
                }
                else if (FilesHelpers.IsSupportedVideo(fileSource.FileType))
                {
                    if (_hasFfmpeg.Value && TryExtractVideoFrameWithFfmpeg(fileSource.Path, cacheFile, requestedSize))
                        return cacheFile;
                }
                else if (FilesHelpers.IsSupportedImage(fileSource.FileType))
                {
                    return fileSource.Path;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Thumbnail generation failed for '{Path}'.", fileSource.Path);
            }

            return null;
        }, cancellationToken);
    }

    private string GetCacheFilePath(string filePath)
    {
        FileInfo fi = new(filePath);
        string key = $"{filePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        string hex = Convert.ToHexString(hash)[..24].ToLowerInvariant();
        return Path.Combine(_cacheDir, hex + ".jpg");
    }

    private static string? FindFolderCover(string mediaFilePath)
    {
        string? dir = Path.GetDirectoryName(mediaFilePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            return null;

        try
        {
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                string name = Path.GetFileName(file);
                if (CoverFileNames.Contains(name))
                    return file;
            }
        }
        catch
        {
            // Ignore unreadable directories
        }

        return null;
    }

    private bool TryExtractAudioCoverWithFfmpeg(string audioPath, string destinationPath)
    {
        string tempPath = destinationPath + $".{Environment.ProcessId}.audio.tmp.jpg";
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "ffmpeg",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-loglevel");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(audioPath);
            psi.ArgumentList.Add("-an");
            psi.ArgumentList.Add("-vframes");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-c:v");
            psi.ArgumentList.Add("mjpeg");
            psi.ArgumentList.Add(tempPath);

            using Process? proc = Process.Start(psi);
            if (proc is null) return false;
            if (!proc.WaitForExit(8000))
            {
                try { proc.Kill(true); } catch { }
                return false;
            }

            if (proc.ExitCode == 0 && File.Exists(tempPath) && new FileInfo(tempPath).Length > 0)
            {
                File.Move(tempPath, destinationPath, overwrite: true);
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "ffmpeg audio cover extraction failed for '{Path}'.", audioPath);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }

        return false;
    }

    private bool TryExtractVideoFrameWithFfmpeg(string videoPath, string destinationPath, int maxSize)
    {
        string tempPath = destinationPath + $".{Environment.ProcessId}.tmp.jpg";
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "ffmpeg",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-loglevel");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add("00:00:01");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(videoPath);
            psi.ArgumentList.Add("-frames:v");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-vf");
            psi.ArgumentList.Add($"scale='min({maxSize},iw)':-1");
            psi.ArgumentList.Add(tempPath);

            using Process? proc = Process.Start(psi);
            if (proc is null) return false;
            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(true); } catch { }
                return false;
            }

            // If video was shorter than 1s, retry at 0s
            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
            {
                psi.ArgumentList[5] = "00:00:00";
                using Process? retry = Process.Start(psi);
                if (retry is null) return false;
                if (!retry.WaitForExit(10000))
                {
                    try { retry.Kill(true); } catch { }
                    return false;
                }
            }

            if (File.Exists(tempPath) && new FileInfo(tempPath).Length > 0)
            {
                File.Move(tempPath, destinationPath, overwrite: true);
                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "ffmpeg thumbnail extraction failed for '{Path}'.", videoPath);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }

        return false;
    }

    private static void WriteAtomic(string destinationPath, byte[] bytes)
    {
        string tempPath = destinationPath + $".{Environment.ProcessId}.tmp";
        File.WriteAllBytes(tempPath, bytes);
        File.Move(tempPath, destinationPath, overwrite: true);
    }

    private static bool DetectFfmpeg()
    {
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "ffmpeg",
                Arguments = "-version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using Process? proc = Process.Start(psi);
            if (proc is null) return false;
            return proc.WaitForExit(3000) && proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
