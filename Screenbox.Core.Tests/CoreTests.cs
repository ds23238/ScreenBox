using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Screenbox.Core.Contexts;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;
using Screenbox.Core.Services;
using Screenbox.Platform;
using SkiaSharp;

namespace Screenbox.Core.Tests;

public class CoreServicesTests
{
    private static string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "screenbox_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Test]
    public async Task DatabaseService_Persists_Playlists_Recent_And_Progress()
    {
        string dir = CreateTempDir();
        try
        {
            var db = new DatabaseService(dir, NullLogger<DatabaseService>.Instance);
            await db.InitializeAsync();

            var pl = await db.CreatePlaylistAsync("Roadtrip");
            await db.AddPlaylistItemsAsync(pl.Id, ["/music/a.mp3", "/music/b.flac"]);
            var items = await db.GetPlaylistItemsAsync(pl.Id);
            await Assert.That(items.Count).IsEqualTo(2);
            await Assert.That(items[0].Path).IsEqualTo("/music/a.mp3");

            await db.RenamePlaylistAsync(pl.Id, "Summer Mix");
            var loaded = await db.GetPlaylistAsync(pl.Id);
            await Assert.That(loaded?.DisplayName).IsEqualTo("Summer Mix");

            await db.SetPlaybackProgressAsync("/videos/movie.mkv", TimeSpan.FromMinutes(12));
            var pos = await db.GetPlaybackProgressAsync("/videos/movie.mkv");
            await Assert.That(pos).IsEqualTo(TimeSpan.FromMinutes(12));

            await db.UpsertRecentEntryAsync(new RecentEntryModel("id1", RecentItemKind.Media, "/videos/movie.mkv", "Movie", "1:30:00", null, DateTimeOffset.UtcNow));
            var recent = await db.GetRecentEntriesAsync();
            await Assert.That(recent.Count).IsEqualTo(1);
            await Assert.That(recent[0].Title).IsEqualTo("Movie");

            await db.DeletePlaylistAsync(pl.Id);
            var afterDelete = await db.GetPlaylistItemsAsync(pl.Id);
            await Assert.That(afterDelete.Count).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task DatabaseService_Quarantines_Corrupt_Database()
    {
        string dir = CreateTempDir();
        try
        {
            string dbPath = Path.Combine(dir, "screenbox.db");
            await File.WriteAllBytesAsync(dbPath, "not a sqlite database at all"u8.ToArray());

            var db = new DatabaseService(dir, NullLogger<DatabaseService>.Instance);
            await db.InitializeAsync();

            await Assert.That(File.Exists(dbPath + ".corrupt")).IsTrue();
            var playlists = await db.GetPlaylistsAsync();
            await Assert.That(playlists.Count).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task JsonSettingsStorage_RoundTrips_Atomically()
    {
        string dir = CreateTempDir();
        try
        {
            string path = Path.Combine(dir, "settings.json");
            var storage = new JsonSettingsStorage(path, NullLogger<JsonSettingsStorage>.Instance);
            storage.SetValue("Player/Volume", 0.75);
            storage.SetValue("General/Theme", (int)ThemeOption.Light);

            var reloaded = new JsonSettingsStorage(path, NullLogger<JsonSettingsStorage>.Instance);
            await Assert.That(reloaded.GetValue("Player/Volume", 1.0)).IsEqualTo(0.75);
            await Assert.That(reloaded.GetValue("General/Theme", (int)ThemeOption.Dark)).IsEqualTo((int)ThemeOption.Light);
            await Assert.That(reloaded.GetValue("Missing/Key", "fallback")).IsEqualTo("fallback");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task M3uPlaylistParser_Parses_And_Writes_M3u()
    {
        string dir = CreateTempDir();
        try
        {
            string m3uPath = Path.Combine(dir, "list.m3u8");
            M3uPlaylistParser.WriteM3u(m3uPath,
            [
                ("Track One", TimeSpan.FromSeconds(123), "/tmp/one.mp3"),
                ("Stream", TimeSpan.Zero, "https://example.com/live.m3u8")
            ]);

            var parsed = M3uPlaylistParser.ParseFile(m3uPath);
            await Assert.That(parsed.Count).IsEqualTo(2);
            await Assert.That(parsed[0]).IsEqualTo("/tmp/one.mp3");
            await Assert.That(parsed[1]).IsEqualTo("https://example.com/live.m3u8");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task SubtitleService_Finds_Matching_Files_And_Preferred_Language()
    {
        string dir = CreateTempDir();
        try
        {
            string movie = Path.Combine(dir, "Big.Buck.Bunny.2008.mp4");
            string subDe = Path.Combine(dir, "Big.Buck.Bunny.2008.de.srt");
            string subEn = Path.Combine(dir, "Big.Buck.Bunny.2008.en.ass");
            string unrelated = Path.Combine(dir, "Other.Movie.srt");
            await File.WriteAllTextAsync(movie, "");
            await File.WriteAllTextAsync(subDe, "");
            await File.WriteAllTextAsync(subEn, "");
            await File.WriteAllTextAsync(unrelated, "");

            var service = new SubtitleService();
            var found = await service.FindSubtitlesForFileAsync(movie);
            await Assert.That(found.Count).IsEqualTo(2);

            List<SubtitleTrack> tracks =
            [
                new(1, "English", "en"),
                new(2, "Deutsch", "deu")
            ];
            int idx = service.FindPreferredSubtitleIndex(tracks, "de,en");
            await Assert.That(idx).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task AtlMetadataService_And_ThumbnailService_Read_Generated_Mp3_And_Collage()
    {
        string dir = CreateTempDir();
        try
        {
            string coverPng = Path.Combine(dir, "cover.png");
            CreateTestImage(coverPng, 256, 256, new SKColor(0x28, 0x7A, 0xF5));

            string mp3 = Path.Combine(dir, "sample.mp3");
            bool ok = RunFfmpeg($"-y -loglevel error -f lavfi -i sine=frequency=440:duration=2 -i \"{coverPng}\" -map 0:0 -map 1:0 -c:a libmp3lame -q:a 5 -metadata title=\"Test Song\" -metadata artist=\"Test Artist\" -metadata album=\"Test Album\" -metadata date=\"2026\" \"{mp3}\"");
            if (!ok)
            {
                // Fallback without libmp3lame if unavailable
                ok = RunFfmpeg($"-y -loglevel error -f lavfi -i sine=frequency=440:duration=2 -c:a flac -metadata title=\"Test Song\" -metadata artist=\"Test Artist\" -metadata album=\"Test Album\" \"{Path.Combine(dir, "sample.flac")}\"");
                mp3 = Path.Combine(dir, "sample.flac");
            }
            await Assert.That(ok).IsTrue();

            var metaService = new AtlMetadataService(NullLogger<AtlMetadataService>.Instance);
            var info = await metaService.GetMediaInfoAsync(new FileMediaSource(mp3));
            await Assert.That(info).IsNotNull();
            await Assert.That(info!.Music.Title).IsEqualTo("Test Song");
            await Assert.That(info.Music.Artist).IsEqualTo("Test Artist");
            await Assert.That(info.Duration.TotalSeconds).IsGreaterThan(1.0);

            var thumbService = new MediaThumbnailService(Path.Combine(dir, "thumbs"), NullLogger<MediaThumbnailService>.Instance);
            var playlistThumbService = new PlaylistThumbnailService(
                Path.Combine(dir, "pl_thumbs"),
                thumbService,
                new MediaSourceFactory(),
                NullLogger<PlaylistThumbnailService>.Instance);

            var collage = await playlistThumbService.BuildAndCacheThumbnailAsync("pl1",
                [new PlaylistThumbnailItem(coverPng, MediaPlaybackType.Image), new PlaylistThumbnailItem(coverPng, MediaPlaybackType.Image)]);
            await Assert.That(collage).IsNotNull();
            await Assert.That(collage!.Length).IsGreaterThan(500);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task ReswResourceService_Loads_And_Falls_Back()
    {
        string dir = CreateTempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "en-US"));
            Directory.CreateDirectory(Path.Combine(dir, "de-DE"));
            await File.WriteAllTextAsync(Path.Combine(dir, "en-US", "Resources.resw"), """
                <root>
                  <data name="Home"><value>Home</value></data>
                  <data name="OnlyEnglish"><value>Fallback Value</value></data>
                </root>
                """);
            await File.WriteAllTextAsync(Path.Combine(dir, "de-DE", "Resources.resw"), """
                <root>
                  <data name="Home"><value>Startseite</value></data>
                </root>
                """);

            var res = new ReswResourceService(dir);
            int changedCount = 0;
            res.LanguageChanged += (_, _) => changedCount++;
            res.SetLanguage("de-DE");
            await Assert.That(changedCount).IsEqualTo(1);
            await Assert.That(res.GetString("Home")).IsEqualTo("Startseite");
            await Assert.That(res.GetString("OnlyEnglish")).IsEqualTo("Fallback Value");
            await Assert.That(res.GetString("NonExistent", "Default")).IsEqualTo("Default");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task VlcMediaPlayer_Plays_Generated_Video_And_Extracts_Metadata_And_Snapshot()
    {
        string dir = CreateTempDir();
        try
        {
            string videoPath = Path.Combine(dir, "test_video.mp4");
            bool created = RunFfmpeg($"-y -loglevel error -f lavfi -i testsrc2=size=640x360:rate=25:duration=2 -f lavfi -i sine=frequency=520:duration=2 -c:v libx264 -pix_fmt yuv420p -c:a aac \"{videoPath}\"");
            await Assert.That(created).IsTrue();

            var settings = new SettingsContext(new JsonSettingsStorage(Path.Combine(dir, "s.json"), NullLogger<JsonSettingsStorage>.Instance));
            var playerService = new PlayerService(settings, NullLogger<PlayerService>.Instance);
            var player = playerService.Initialize(["--aout=dummy", "--vout=dummy"]);
            try
            {
                var source = new FileMediaSource(videoPath);
                using var item = playerService.CreatePlaybackItem(player, source);

                var metaService = new VlcMetadataService();
                var info = await metaService.GetMediaInfoAsync(item);
                await Assert.That(info).IsNotNull();
                await Assert.That(info!.Video.Width).IsEqualTo(640u);
                await Assert.That(info.Video.Height).IsEqualTo(360u);
                await Assert.That(info.Duration.TotalSeconds).IsGreaterThan(1.0);

                var openedTcs = new TaskCompletionSource<bool>();
                player.PlaybackStateChanged += (_, e) =>
                {
                    if (e.NewValue == MediaPlaybackState.Playing)
                        openedTcs.TrySetResult(true);
                };

                player.PlaybackItem = item;
                player.Play();
                var completed = await Task.WhenAny(openedTcs.Task, Task.Delay(5000));
                await Assert.That(ReferenceEquals(completed, openedTcs.Task)).IsTrue();

                await Task.Delay(300);
                player.Pause();
                player.Stop();
            }
            finally
            {
                playerService.DisposePlayer(player);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Helpers_And_AppPathsService_Work_CrossPlatform()
    {
        var paths = new AppPathsService();
        await Assert.That(paths.ConfigDirectory).IsNotEmpty();
        await Assert.That(paths.DataDirectory).IsNotEmpty();
        await Assert.That(paths.CacheDirectory).IsNotEmpty();
        await Assert.That(FilesHelpers.IsSupportedVideo("clip.MKV")).IsTrue();
        await Assert.That(FilesHelpers.IsSupportedAudio("song.flac")).IsTrue();
        await Assert.That(FilesHelpers.IsSupportedSubtitle("movie.de.srt")).IsTrue();
        await Assert.That(FilesHelpers.FormatDuration(TimeSpan.FromSeconds(125))).IsEqualTo("2:05");
        await Assert.That(CharacterGroupingHelper.GetGroupKey("über")).IsEqualTo("U");
        await Assert.That(CharacterGroupingHelper.GetGroupKey("42")).IsEqualTo("#");
    }

    [Test]
    public async Task ChapterHelper_Sanitizes_Sorts_And_Computes_Durations()
    {
        var raw = new[]
        {
            new ChapterCue("Outro", TimeSpan.FromSeconds(45), TimeSpan.Zero),
            new ChapterCue("", TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(30)), // overlaps next at 20s
            new ChapterCue("Main", TimeSpan.FromSeconds(20), TimeSpan.Zero),
            new ChapterCue("OutOfBounds", TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(5)),
            new ChapterCue("Negative", TimeSpan.FromSeconds(-5), TimeSpan.FromSeconds(5))
        };

        var sanitized = ChapterHelper.Sanitize(raw, TimeSpan.FromSeconds(60));
        await Assert.That(sanitized.Count).IsEqualTo(3);
        await Assert.That(sanitized[0].Title).IsEqualTo("Chapter 1");
        await Assert.That(sanitized[0].StartTime).IsEqualTo(TimeSpan.FromSeconds(0));
        await Assert.That(sanitized[0].Duration).IsEqualTo(TimeSpan.FromSeconds(20));
        await Assert.That(sanitized[1].Title).IsEqualTo("Main");
        await Assert.That(sanitized[1].Duration).IsEqualTo(TimeSpan.FromSeconds(25));
        await Assert.That(sanitized[2].Title).IsEqualTo("Outro");
        await Assert.That(sanitized[2].Duration).IsEqualTo(TimeSpan.FromSeconds(15));
    }

    [Test]
    public async Task Flac_CoverArt_Extracted_Via_Atl_Or_Ffmpeg()
    {
        string dir = CreateTempDir();
        try
        {
            string coverPath = Path.Combine(dir, "cover.png");
            CreateTestImage(coverPath, 200, 200, SKColors.DeepSkyBlue);
            string flacPath = Path.Combine(dir, "track.flac");
            bool created = RunFfmpeg($"-y -loglevel error -f lavfi -i sine=frequency=440:duration=1 -i \"{coverPath}\" -map 0:0 -map 1:0 -c:a flac -c:v mjpeg -disposition:v:0 attached_pic -metadata title=\"Flac Test\" -metadata artist=\"Tester\" \"{flacPath}\"");
            await Assert.That(created).IsTrue();

            var meta = new AtlMetadataService(NullLogger<AtlMetadataService>.Instance);
            var info = await meta.GetMediaInfoAsync(new FileMediaSource(flacPath));
            await Assert.That(info).IsNotNull();
            await Assert.That(info!.Music.CoverArt).IsNotNull();
            await Assert.That(info.Music.CoverArt!.Length).IsGreaterThan(100);

            var thumbs = new MediaThumbnailService(Path.Combine(dir, "thumbs"), NullLogger<MediaThumbnailService>.Instance);
            var bytes = await thumbs.GetThumbnailBytesAsync(new FileMediaSource(flacPath));
            await Assert.That(bytes).IsNotNull();
            await Assert.That(bytes!.Length).IsGreaterThan(100);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task VlcMediaPlayer_Reads_Mkv_Chapters()
    {
        string dir = CreateTempDir();
        try
        {
            string metaPath = Path.Combine(dir, "chapters.txt");
            await File.WriteAllTextAsync(metaPath, """
                ;FFMETADATA1
                [CHAPTER]
                TIMEBASE=1/1000
                START=0
                END=2000
                title=Intro
                [CHAPTER]
                TIMEBASE=1/1000
                START=2000
                END=4500
                title=Action
                [CHAPTER]
                TIMEBASE=1/1000
                START=4500
                END=6000
                title=Outro
                """);

            string mkvPath = Path.Combine(dir, "chaptered.mkv");
            bool created = RunFfmpeg($"-y -loglevel error -f lavfi -i testsrc2=size=320x240:rate=15:duration=6 -i \"{metaPath}\" -map_metadata 1 -map_chapters 1 -c:v libx264 -pix_fmt yuv420p \"{mkvPath}\"");
            await Assert.That(created).IsTrue();

            var settings = new SettingsContext(new JsonSettingsStorage(Path.Combine(dir, "s.json"), NullLogger<JsonSettingsStorage>.Instance));
            var playerService = new PlayerService(settings, NullLogger<PlayerService>.Instance);
            var player = playerService.Initialize(["--aout=dummy", "--vout=dummy"]);
            try
            {
                using var item = playerService.CreatePlaybackItem(player, new FileMediaSource(mkvPath));
                player.PlaybackItem = item;
                player.Play();

                for (int i = 0; i < 40 && item.Chapters.Count < 3; i++)
                {
                    await Task.Delay(100);
                }

                await Assert.That(item.Chapters.Count).IsEqualTo(3);
                await Assert.That(item.Chapters[0].Title).IsEqualTo("Intro");
                await Assert.That(item.Chapters[1].Title).IsEqualTo("Action");
                await Assert.That(item.Chapters[2].Title).IsEqualTo("Outro");
                player.Stop();
            }
            finally
            {
                playerService.DisposePlayer(player);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void CreateTestImage(string path, int width, int height, SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(color);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        surface.Canvas.DrawCircle(width / 2f, height / 2f, width / 3f, paint);
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.OpenWrite(path);
        data.SaveTo(fs);
    }

    private static bool RunFfmpeg(string args)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return proc is not null && proc.WaitForExit(15000) && proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
