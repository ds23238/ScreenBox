using System;
using System.IO;
using Screenbox.Core.Services;

namespace Screenbox.Platform;

/// <summary>
/// Resolves application config, data, cache, and user media directories following
/// XDG Base Directory Specification on Linux and standard folders on Windows.
/// </summary>
public sealed class AppPathsService : IAppPathsService
{
    public string ConfigDirectory { get; }
    public string DataDirectory { get; }
    public string CacheDirectory { get; }
    public string ThumbnailsDirectory { get; }
    public string PlaylistThumbnailsDirectory { get; }
    public string DefaultMusicFolder { get; }
    public string DefaultVideosFolder { get; }
    public string DefaultPicturesFolder { get; }
    public string IpcEndpointPath { get; }

    public AppPathsService()
    {
        if (OperatingSystem.IsLinux())
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string configHome = GetEnvOrFallback("XDG_CONFIG_HOME", Path.Combine(home, ".config"));
            string dataHome = GetEnvOrFallback("XDG_DATA_HOME", Path.Combine(home, ".local", "share"));
            string cacheHome = GetEnvOrFallback("XDG_CACHE_HOME", Path.Combine(home, ".cache"));

            ConfigDirectory = Path.Combine(configHome, "screenbox");
            DataDirectory = Path.Combine(dataHome, "screenbox");
            CacheDirectory = Path.Combine(cacheHome, "screenbox");
            IpcEndpointPath = Path.Combine(CacheDirectory, "ipc.sock");

            DefaultMusicFolder = ReadXdgUserDir(configHome, home, "XDG_MUSIC_DIR", "Music");
            DefaultVideosFolder = ReadXdgUserDir(configHome, home, "XDG_VIDEOS_DIR", "Videos");
            DefaultPicturesFolder = ReadXdgUserDir(configHome, home, "XDG_PICTURES_DIR", "Pictures");
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            ConfigDirectory = Path.Combine(appData, "Screenbox");
            DataDirectory = Path.Combine(localAppData, "Screenbox");
            CacheDirectory = Path.Combine(localAppData, "Screenbox", "Cache");
            IpcEndpointPath = "Screenbox_SingleInstance_Pipe";

            DefaultMusicFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            DefaultVideosFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            DefaultPicturesFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        }

        ThumbnailsDirectory = Path.Combine(CacheDirectory, "Thumbnails");
        PlaylistThumbnailsDirectory = Path.Combine(CacheDirectory, "PlaylistThumbnails");
    }

    private static string GetEnvOrFallback(string variable, string fallback)
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        return !string.IsNullOrWhiteSpace(value) ? value : fallback;
    }

    private static string ReadXdgUserDir(string configHome, string home, string key, string defaultFolderName)
    {
        try
        {
            string file = Path.Combine(configHome, "user-dirs.dirs");
            if (File.Exists(file))
            {
                foreach (string raw in File.ReadLines(file))
                {
                    string line = raw.Trim();
                    if (!line.StartsWith(key + "=", StringComparison.Ordinal))
                        continue;
                    string value = line[(key.Length + 1)..].Trim().Trim('"');
                    value = value.Replace("$HOME", home, StringComparison.Ordinal);
                    if (!string.IsNullOrWhiteSpace(value))
                        return value;
                }
            }
        }
        catch
        {
        }

        return Path.Combine(home, defaultFolderName);
    }
}
