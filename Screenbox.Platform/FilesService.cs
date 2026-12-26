using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Helpers;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;
using Screenbox.Core.Services;
using Tmds.DBus.Protocol;

namespace Screenbox.Platform;

public sealed class FilesService : IFilesService
{
    private readonly IAppPathsService _paths;
    private readonly ILogger<FilesService> _logger;

    private static readonly string[] IgnoredLinuxFsTypes =
    [
        "proc", "sysfs", "tmpfs", "devtmpfs", "devpts", "cgroup", "cgroup2",
        "overlay", "squashfs", "nsfs", "debugfs", "securityfs", "tracefs",
        "fusectl", "mqueue", "hugetlbfs", "pstore", "autofs", "bpf", "configfs"
    ];

    public FilesService(IAppPathsService paths, ILogger<FilesService> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public bool FileExists(string path) => !string.IsNullOrEmpty(path) && File.Exists(path);
    public bool DirectoryExists(string path) => !string.IsNullOrEmpty(path) && Directory.Exists(path);

    public IReadOnlyList<string> GetNeighboringMediaFiles(string filePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return [filePath];

            var files = Directory.EnumerateFiles(dir)
                .Where(FilesHelpers.IsSupported)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return files.Count > 0 ? files : [filePath];
        }
        catch
        {
            return [filePath];
        }
    }

    public IReadOnlyList<StorageItemInfo> ListDirectory(string folderPath, bool includeUnsupportedFiles = false)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return [];

        List<StorageItemInfo> items = [];
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(folderPath).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith('.')) continue;
                DirectoryInfo di = new(dir);
                items.Add(new StorageItemInfo(dir, name, true, 0, di.LastWriteTimeUtc));
            }

            foreach (string file in Directory.EnumerateFiles(folderPath).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(file);
                if (name.StartsWith('.')) continue;
                if (!includeUnsupportedFiles && !FilesHelpers.IsSupported(file))
                    continue;
                FileInfo fi = new(file);
                items.Add(new StorageItemInfo(file, name, false, fi.Length, fi.LastWriteTimeUtc));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not list directory '{Dir}'.", folderPath);
        }

        return items;
    }

    public IReadOnlyList<StorageItemInfo> GetRemovableAndUserDrives()
    {
        List<StorageItemInfo> result = [];
        if (OperatingSystem.IsLinux())
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            AddIfExists(result, home, "Home");
            AddIfExists(result, _paths.DefaultMusicFolder, "Music");
            AddIfExists(result, _paths.DefaultVideosFolder, "Videos");
            AddIfExists(result, _paths.DefaultPicturesFolder, "Pictures");

            try
            {
                if (File.Exists("/proc/mounts"))
                {
                    foreach (string line in File.ReadLines("/proc/mounts"))
                    {
                        string[] parts = line.Split(' ');
                        if (parts.Length < 3) continue;
                        string mountPoint = parts[1].Replace("\\040", " ", StringComparison.Ordinal);
                        string fsType = parts[2];
                        if (IgnoredLinuxFsTypes.Contains(fsType, StringComparer.OrdinalIgnoreCase))
                            continue;
                        if (mountPoint.StartsWith("/media/", StringComparison.Ordinal) ||
                            mountPoint.StartsWith("/run/media/", StringComparison.Ordinal) ||
                            mountPoint.StartsWith("/mnt/", StringComparison.Ordinal))
                        {
                            AddIfExists(result, mountPoint, Path.GetFileName(mountPoint));
                        }
                    }
                }
            }
            catch
            {
            }
        }
        else
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? drive.Name
                        : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                    result.Add(new StorageItemInfo(drive.RootDirectory.FullName, label, true, drive.TotalSize));
                }
                catch
                {
                }
            }
        }

        return result;
    }

    private static void AddIfExists(List<StorageItemInfo> list, string path, string displayName)
    {
        if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && !list.Any(i => i.Path == path))
        {
            list.Add(new StorageItemInfo(path, string.IsNullOrWhiteSpace(displayName) ? path : displayName, true));
        }
    }

    public async Task<bool> OpenFileLocationAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string full = Path.GetFullPath(path);

        if (OperatingSystem.IsLinux())
        {
            if (await TryShowItemViaFileManager1Async(full))
                return true;

            string? dir = File.Exists(full) ? Path.GetDirectoryName(full) : full;
            return !string.IsNullOrEmpty(dir) && TryStartProcess("xdg-open", dir);
        }

        if (OperatingSystem.IsWindows())
        {
            return TryStartProcess("explorer.exe", File.Exists(full) ? $"/select,\"{full}\"" : $"\"{full}\"");
        }

        return false;
    }

    public Task<bool> OpenFolderAsync(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return Task.FromResult(false);

        if (OperatingSystem.IsLinux())
            return Task.FromResult(TryStartProcess("xdg-open", folderPath));

        if (OperatingSystem.IsWindows())
            return Task.FromResult(TryStartProcess("explorer.exe", $"\"{folderPath}\""));

        return Task.FromResult(false);
    }

    public Task<string?> SaveSnapshotAsync(IMediaPlayer mediaPlayer, string? destinationFolder = null)
    {
        string folder = !string.IsNullOrWhiteSpace(destinationFolder)
            ? destinationFolder
            : _paths.DefaultPicturesFolder;

        if (string.IsNullOrWhiteSpace(folder))
            folder = _paths.DataDirectory;

        Directory.CreateDirectory(folder);
        var before = new HashSet<string>(Directory.EnumerateFiles(folder, "Screenbox_*.png"));
        bool ok = mediaPlayer.TryTakeSnapshot(folder);
        if (!ok) return Task.FromResult<string?>(null);

        string? created = Directory.EnumerateFiles(folder, "Screenbox_*.png")
            .FirstOrDefault(f => !before.Contains(f))
            ?? Directory.EnumerateFiles(folder, "Screenbox_*.png")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

        return Task.FromResult(created);
    }

    private async Task<bool> TryShowItemViaFileManager1Async(string fullPath)
    {
        try
        {
            string? addr = DBusAddress.Session;
            if (string.IsNullOrEmpty(addr)) return false;

            using DBusConnection connection = new(addr);
            await connection.ConnectAsync();

            MessageBuffer message = CreateShowItemsMessage(connection, new Uri(fullPath).AbsoluteUri);
            await connection.CallMethodAsync(message);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "FileManager1.ShowItems unavailable, falling back to xdg-open.");
            return false;
        }
    }

    private static MessageBuffer CreateShowItemsMessage(DBusConnection connection, string fileUri)
    {
        MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: "org.freedesktop.FileManager1",
            path: "/org/freedesktop/FileManager1",
            @interface: "org.freedesktop.FileManager1",
            signature: "ass",
            member: "ShowItems");
        ArrayStart arr = writer.WriteArrayStart(DBusType.String);
        writer.WriteString(fileUri);
        writer.WriteArrayEnd(arr);
        writer.WriteString(string.Empty);
        return writer.CreateMessage();
    }

    private bool TryStartProcess(string fileName, string argument)
    {
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = fileName,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (OperatingSystem.IsLinux())
                psi.ArgumentList.Add(argument);
            else
                psi.Arguments = argument;

            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to launch '{Exe}' with '{Arg}'.", fileName, argument);
            return false;
        }
    }
}
