using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using FluentAvalonia.UI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Screenbox.App.Dialogs;
using Screenbox.App.Services;
using Screenbox.App.Views;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;
using Screenbox.Core.ViewModels;
using SkiaSharp;

namespace Screenbox.App;

public partial class MainWindow : Window
{
    private readonly PlayQueueCoordinator _queue;
    private readonly LibraryCoordinator _library;
    private readonly PlayerContext _playerContext;
    private readonly PlayerControlsViewModel _playerVm;
    private readonly HomeViewModel _homeVm;
    private readonly LibraryPagesViewModel _libraryVm;
    private readonly SettingsViewModel _settingsVm;
    private readonly INavigationService _navigation;
    private readonly ISingleInstanceService _singleInstance;
    private readonly IDatabaseService _database;

    private readonly Dictionary<NavigationPageKey, Control> _mountedPages = [];

    private bool _paneExpanded = true;

    public MainWindow()
    {
        InitializeComponent();

        if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 34;
            WindowsDragStrip.IsVisible = true;
        }

        var sp = App.Services;
        sp.GetRequiredService<AvaloniaWindowService>().Attach(this);
        sp.GetRequiredService<AvaloniaFilePickerService>().Attach(this);

        _queue = sp.GetRequiredService<PlayQueueCoordinator>();
        _library = sp.GetRequiredService<LibraryCoordinator>();
        _playerContext = sp.GetRequiredService<PlayerContext>();
        _playerVm = sp.GetRequiredService<PlayerControlsViewModel>();
        _homeVm = sp.GetRequiredService<HomeViewModel>();
        _libraryVm = sp.GetRequiredService<LibraryPagesViewModel>();
        _settingsVm = sp.GetRequiredService<SettingsViewModel>();
        _navigation = sp.GetRequiredService<INavigationService>();
        _singleInstance = sp.GetRequiredService<ISingleInstanceService>();
        _database = sp.GetRequiredService<IDatabaseService>();

        MiniPlayer.DataContext = _playerVm;
        PlayerOverlay.DataContext = _playerVm;

        _navigation.Navigated += (_, args) => ShowPage(args.Page);
        _playerContext.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PlayerContext.Visibility) or nameof(PlayerContext.HasActiveMedia))
                UpdatePlayerSurfaceVisibility();
        };

        RegisterMessages();
        AddHandler(DragDrop.DropEvent, OnFileDrop);
        KeyDown += OnWindowKeyDown;
        Opened += OnWindowOpened;

        ShowPage(NavigationPageKey.Home);
        UpdatePlayerSurfaceVisibility();
    }

    private Control GetOrMountPage(NavigationPageKey page)
    {
        if (_mountedPages.TryGetValue(page, out var existing))
            return existing;

        Control control = page switch
        {
            NavigationPageKey.Home => new HomePage { DataContext = _homeVm },
            NavigationPageKey.Music => new MusicPage { DataContext = _libraryVm },
            NavigationPageKey.Videos => new VideosPage { DataContext = _libraryVm },
            NavigationPageKey.Network => new NetworkPage { DataContext = _libraryVm },
            NavigationPageKey.Playlists => new PlaylistsPage { DataContext = _libraryVm },
            NavigationPageKey.PlayQueue => new PlayQueuePage { DataContext = _playerVm },
            NavigationPageKey.Search => new SearchResultPage { DataContext = _libraryVm },
            NavigationPageKey.Settings => new SettingsPage { DataContext = _settingsVm },
            _ => new HomePage { DataContext = _homeVm }
        };

        _mountedPages[page] = control;
        PageHost.Children.Add(control);
        return control;
    }

    private void RegisterMessages()
    {
        WeakReferenceMessenger.Default.Register<NotificationMessage>(this, (_, m) =>
            Dispatcher.UIThread.Post(() =>
            {
                NotificationBar.Title = m.Title;
                NotificationBar.Message = m.Message ?? string.Empty;
                NotificationBar.Severity = m.Level switch
                {
                    NotificationLevel.Success => FAInfoBarSeverity.Success,
                    NotificationLevel.Warning => FAInfoBarSeverity.Warning,
                    NotificationLevel.Error => FAInfoBarSeverity.Error,
                    _ => FAInfoBarSeverity.Informational
                };
                NotificationBar.IsOpen = true;
            }));

        WeakReferenceMessenger.Default.Register<OpenUrlMessage>(this, (_, m) =>
            Dispatcher.UIThread.Post(() => _ = _queue.PlayFilesAsync([m.Uri.AbsoluteUri], enqueueNeighbors: false)));

        WeakReferenceMessenger.Default.Register<NavigateToPageMessage>(this, (_, m) =>
            Dispatcher.UIThread.Post(() => _navigation.Navigate(m.Page, m.Parameter)));

        WeakReferenceMessenger.Default.Register<ShowPropertiesMessage>(this, (_, m) =>
            Dispatcher.UIThread.Post(async () => await AppDialogs.ShowPropertiesDialogAsync(this, m.Info, m.Location)));

        WeakReferenceMessenger.Default.Register<RequestLoginDialogMessage>(this, (_, m) =>
            Dispatcher.UIThread.Post(async () =>
            {
                var (u, p, store) = await AppDialogs.ShowLoginDialogAsync(this, m.Title, m.Text, m.DefaultUsername);
                m.Callback(u, p, store);
            }));
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        try
        {
            await _database.InitializeAsync();
            await _library.RefreshAllAsync();

            if (Program.ScreenshotVerifyDir is { Length: > 0 } outDir)
            {
                await RunScreenshotVerificationAsync(outDir);
                return;
            }

            _singleInstance.ArgumentsReceived += (_, args) =>
                Dispatcher.UIThread.Post(() => _ = _queue.PlayFilesAsync(args, enqueueNeighbors: args.Count == 1));
            _singleInstance.StartServer();

            if (Program.StartupMediaArgs.Length > 0)
            {
                await _queue.PlayFilesAsync(Program.StartupMediaArgs, enqueueNeighbors: Program.StartupMediaArgs.Length == 1);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private void ShowPage(NavigationPageKey page)
    {
        Control target = GetOrMountPage(page);
        foreach (Control child in PageHost.Children)
        {
            child.IsVisible = ReferenceEquals(child, target);
        }

        BackButton.IsEnabled = _navigation.CanGoBack;
        SetNavActive(NavHome, IndHome, page == NavigationPageKey.Home);
        SetNavActive(NavMusic, IndMusic, page == NavigationPageKey.Music);
        SetNavActive(NavVideos, IndVideos, page == NavigationPageKey.Videos);
        SetNavActive(NavNetwork, IndNetwork, page == NavigationPageKey.Network);
        SetNavActive(NavPlaylists, IndPlaylists, page == NavigationPageKey.Playlists);
        SetNavActive(NavPlayQueue, IndPlayQueue, page == NavigationPageKey.PlayQueue);
        SetNavActive(NavSettings, IndSettings, page == NavigationPageKey.Settings);
    }

    private static void SetNavActive(Button button, Border indicator, bool active)
    {
        indicator.IsVisible = active;
        if (active) button.Classes.Add("active");
        else button.Classes.Remove("active");
    }

    private void UpdatePlayerSurfaceVisibility()
    {
        bool fullOverlay = _playerContext.Visibility == PlayerVisibilityState.Visible;
        PlayerOverlay.IsVisible = fullOverlay;
        ShellGrid.IsVisible = !fullOverlay;
        MiniPlayer.IsVisible = !fullOverlay && _playerContext.HasActiveMedia;
        if (fullOverlay) PlayerOverlay.Focus();
    }

    private void OnNavClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string tag } && Enum.TryParse<NavigationPageKey>(tag, out var page))
            _navigation.Navigate(page);
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => _navigation.GoBack();

    private void OnTogglePaneClick(object? sender, RoutedEventArgs e)
    {
        _paneExpanded = !_paneExpanded;
        SidebarBorder.Width = _paneExpanded ? 252 : 60;
        SearchBoxContainer.IsVisible = _paneExpanded;
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            _libraryVm.ExecuteSearch(SearchBox.Text);
            _navigation.Navigate(NavigationPageKey.Search);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private async void OnFileDrop(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files is null) return;
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).Cast<string>().ToList();
        if (paths.Count > 0)
            await _queue.PlayFilesAsync(paths, enqueueNeighbors: paths.Count == 1);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        switch (e.Key)
        {
            case Key.Space or Key.K when !ctrl:
                _playerVm.PlayPauseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.J:
                _playerVm.SeekRelativeCommand.Execute(-10.0);
                e.Handled = true;
                break;
            case Key.L:
                _playerVm.SeekRelativeCommand.Execute(10.0);
                e.Handled = true;
                break;
            case Key.Left:
                _playerVm.SeekRelativeCommand.Execute(-5.0);
                e.Handled = true;
                break;
            case Key.Right:
                _playerVm.SeekRelativeCommand.Execute(5.0);
                e.Handled = true;
                break;
            case Key.Up:
                _playerVm.AdjustVolumeCommand.Execute(0.05);
                e.Handled = true;
                break;
            case Key.Down:
                _playerVm.AdjustVolumeCommand.Execute(-0.05);
                e.Handled = true;
                break;
            case Key.M:
                _playerVm.ToggleMuteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F or Key.F11:
                _playerVm.ToggleFullScreenCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                if (_playerVm.IsFullScreen) _playerVm.ToggleFullScreenCommand.Execute(null);
                else if (_playerContext.Visibility == PlayerVisibilityState.Visible) _playerVm.MinimizePlayerCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.OemPeriod:
                _playerVm.StepFrameForwardCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.D1: _playerVm.ResizeWindowPresetCommand.Execute("1"); break;
            case Key.D2: _playerVm.ResizeWindowPresetCommand.Execute("2"); break;
            case Key.D3: _playerVm.ResizeWindowPresetCommand.Execute("3"); break;
            case Key.D4: _playerVm.ResizeWindowPresetCommand.Execute("4"); break;
            case Key.O when ctrl:
                _playerVm.OpenFilesCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.I when ctrl:
                _playerVm.ShowPropertiesCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.K when ctrl:
                _playerVm.StartCastDiscoveryCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private async Task RunScreenshotVerificationAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        string mediaDir = Path.Combine(outDir, "media");
        Directory.CreateDirectory(mediaDir);

        // Generate crisp synthetic album covers and real video/audio files for visual verification
        string[] paletteNames = ["Beaches", "Epiphany Fields", "Dream Lantern", "Campfire Dreams", "Neon Horizon", "Starlight Echo"];
        string[] artists = ["Savant", "scntfc", "RADWIMPS", "Adrian Talens", "Midnight Drive", "Aurora Wave"];
        SKColor[][] gradients =
        [
            [new SKColor(0x8E, 0x2D, 0xE2), new SKColor(0x00, 0xC9, 0xFF)],
            [new SKColor(0xF1, 0x27, 0x11), new SKColor(0xF5, 0xAF, 0x19)],
            [new SKColor(0x14, 0x1E, 0x30), new SKColor(0x24, 0x3B, 0x55)],
            [new SKColor(0x11, 0x99, 0x8E), new SKColor(0x38, 0xEF, 0x7D)],
            [new SKColor(0xFC, 0x46, 0x6B), new SKColor(0x3F, 0x5E, 0xFB)],
            [new SKColor(0x23, 0x25, 0x26), new SKColor(0x41, 0x43, 0x45)]
        ];

        string firstAudioPath = string.Empty;
        for (int i = 0; i < paletteNames.Length; i++)
        {
            string cover = Path.Combine(mediaDir, $"cover_{i}.png");
            CreateGradientArtwork(cover, gradients[i][0], gradients[i][1], paletteNames[i]);
            byte[] coverBytes = await File.ReadAllBytesAsync(cover);

            string fakeLoc = Path.Combine(mediaDir, $"{paletteNames[i]}.mp3");
            if (i == 0)
            {
                firstAudioPath = fakeLoc;
                // Generate real playable audio with embedded artwork
                RunFfmpeg($"-y -loglevel error -f lavfi -i sine=frequency=440:duration=126 -i \"{cover}\" -map 0:0 -map 1:0 -c:a libmp3lame -q:a 5 -metadata title=\"{paletteNames[i]}\" -metadata artist=\"{artists[i]}\" -metadata album=\"Vybz\" \"{fakeLoc}\"");
            }
            else if (i == 2)
            {
                // Keep one video card with default filmstrip placeholder to test placeholder rendering
                fakeLoc = Path.Combine(mediaDir, "Screenbox_Demo_Clip.mp4");
                await _database.UpsertRecentEntryAsync(new RecentEntryModel(fakeLoc, RecentItemKind.Media, fakeLoc, "Screenbox_Demo_Clip", "40:12", null, DateTimeOffset.UtcNow.AddMinutes(-i)));
                continue;
            }
            else
            {
                await File.WriteAllBytesAsync(fakeLoc, []);
            }

            await _database.UpsertRecentEntryAsync(new RecentEntryModel(fakeLoc, RecentItemKind.Media, fakeLoc, paletteNames[i], artists[i], null, DateTimeOffset.UtcNow.AddMinutes(-i)));
            var vm = _libraryVm.VmFactory.GetOrCreate(fakeLoc, paletteNames[i]);
            vm.Artist = artists[i];
            vm.Album = i == 0 ? "Vybz" : paletteNames[i];
            vm.MediaType = MediaPlaybackType.Music;
            vm.Duration = TimeSpan.FromSeconds(126);
            vm.ThumbnailBytes = coverBytes;
            vm.ThumbnailPath = cover;
        }

        // Generate real playable chaptered MKV video for PlayerPage chapter timeline verification
        string chaptersMeta = Path.Combine(mediaDir, "chapters.txt");
        await File.WriteAllTextAsync(chaptersMeta, """
            ;FFMETADATA1
            [CHAPTER]
            TIMEBASE=1/1000
            START=0
            END=5000
            title=Intro
            [CHAPTER]
            TIMEBASE=1/1000
            START=5000
            END=11000
            title=Action
            [CHAPTER]
            TIMEBASE=1/1000
            START=11000
            END=15000
            title=Outro
            """);
        string videoPath = Path.Combine(mediaDir, "sample_chapters.mkv");
        RunFfmpeg($"-y -loglevel error -f lavfi -i testsrc2=size=1280x720:rate=25:duration=15 -f lavfi -i sine=frequency=440:duration=15 -i \"{chaptersMeta}\" -map_metadata 2 -map_chapters 2 -c:v libx264 -pix_fmt yuv420p -c:a aac \"{videoPath}\"");
        await _database.UpsertRecentEntryAsync(new RecentEntryModel(videoPath, RecentItemKind.Media, videoPath, "Chaptered Demo MKV", "0:15", null, DateTimeOffset.UtcNow.AddMinutes(-1)));

        await _library.RefreshRecentAsync();

        // Populate MiniPlayer & Queue with tracks (without blocking on audio output)
        if (!string.IsNullOrEmpty(firstAudioPath) && File.Exists(firstAudioPath))
        {
            var trackVm = _libraryVm.VmFactory.GetOrCreate(firstAudioPath);
            trackVm.IsMediaActive = true;
            trackVm.IsPlaying = false;
            _queue.Items.Clear();
            _queue.Items.Add(new QueueItemViewModel(trackVm));
            foreach (var name in paletteNames.Skip(1))
            {
                string p = Path.Combine(mediaDir, name == paletteNames[2] ? "Screenbox_Demo_Clip.mp4" : $"{name}.mp3");
                _queue.Items.Add(new QueueItemViewModel(_libraryVm.VmFactory.GetOrCreate(p)));
            }
            _queue.CurrentIndex = 0;
            _queue.CurrentItem = _queue.Items[0];
            _playerContext.HasActiveMedia = true;
            _playerContext.IsAudioOnly = true;
            _playerContext.Visibility = PlayerVisibilityState.Minimal;
            _playerVm.Title = "Beaches";
            _playerVm.Subtitle = "Savant – Vybz";
            _playerVm.Duration = TimeSpan.FromSeconds(126);
            _playerVm.DurationSeconds = 126;
            _playerVm.Position = TimeSpan.FromSeconds(87);
            _playerVm.PositionSeconds = 87;
            _playerVm.ThumbnailBytes = trackVm.ThumbnailBytes;
            UpdatePlayerSurfaceVisibility();
        }

        // 1. Capture Home Dark (with cover)
        ((App)Application.Current!).ApplyTheme(ThemeOption.Dark);
        await Task.Delay(700);
        SaveWindowPng(Path.Combine(outDir, "home_dark.png"));

        // 2. Capture Home Dark with NO cover in MiniPlayer
        _playerVm.ThumbnailBytes = null;
        _playerVm.Title = "Track Without Cover";
        _playerVm.Subtitle = string.Empty;
        await Task.Delay(400);
        SaveWindowPng(Path.Combine(outDir, "home_no_cover.png"));

        // Restore cover for subsequent captures
        if (_queue.CurrentItem is not null)
        {
            _playerVm.Title = "Beaches";
            _playerVm.Subtitle = "Savant – Vybz";
            _playerVm.ThumbnailBytes = _queue.CurrentItem.Media.ThumbnailBytes;
        }

        // 3. Capture Music Player Light with Play Queue popover open
        ((App)Application.Current!).ApplyTheme(ThemeOption.Light);
        _playerContext.IsAudioOnly = true;
        _playerContext.Visibility = PlayerVisibilityState.Visible;
        _playerVm.IsPlayQueueOpen = true;
        PlayerOverlay.ForceShowOverlays();
        await Task.Delay(700);
        SaveWindowPng(Path.Combine(outDir, "player_audio_light.png"));

        // 4. Capture PlayerPage with chaptered MKV video & real decoded LibVLC frames
        ((App)Application.Current!).ApplyTheme(ThemeOption.Dark);
        _playerVm.IsPlayQueueOpen = false;
        await _queue.PlayFilesAsync([videoPath], enqueueNeighbors: false, showPlayerIfVideo: true);
        _playerContext.IsAudioOnly = false;
        _playerContext.Visibility = PlayerVisibilityState.Visible;
        PlayerOverlay.ForceShowOverlays();

        // Wait up to 8 seconds for LibVLC to decode real frames and load MKV chapters
        for (int i = 0; i < 40 && (PlayerOverlay.RenderedVideoFrames < 3 || _playerVm.Chapters.Count < 3); i++)
        {
            await Task.Delay(200);
        }
        await Task.Delay(400);
        PlayerOverlay.ForceShowOverlays();
        SaveWindowPng(Path.Combine(outDir, "player_video.png"));

        Console.WriteLine($"SCREENSHOT_VERIFY_DONE lang={App.Services.GetRequiredService<IResourceService>().CurrentLanguage} frames={PlayerOverlay.RenderedVideoFrames} chapters={_playerVm.Chapters.Count} dir={outDir}");
        Close();
    }

    private void SaveWindowPng(string path)
    {
        var pixelSize = new PixelSize((int)(Bounds.Width > 0 ? Bounds.Width : 1280), (int)(Bounds.Height > 0 ? Bounds.Height : 760));
        using var rtb = new RenderTargetBitmap(pixelSize, new Vector(96, 96));
        rtb.Render(this);
#pragma warning disable CS0618
        rtb.Save(path);
#pragma warning restore CS0618
    }

    private static void CreateGradientArtwork(string path, SKColor c1, SKColor c2, string label)
    {
        using var surface = SKSurface.Create(new SKImageInfo(320, 320));
        var canvas = surface.Canvas;
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(320, 320), [c1, c2], SKShaderTileMode.Clamp);
        using var bgPaint = new SKPaint { Shader = shader, IsAntialias = true };
        canvas.DrawRect(0, 0, 320, 320, bgPaint);

        using var ring = new SKPaint { Color = new SKColor(255, 255, 255, 70), IsStroke = true, StrokeWidth = 6, IsAntialias = true };
        canvas.DrawCircle(160, 160, 92, ring);
        using var dot = new SKPaint { Color = new SKColor(255, 255, 255, 110), IsAntialias = true };
        canvas.DrawCircle(220, 100, 36, dot);

        using var font = new SKFont(SKTypeface.Default, 28);
        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(label.Split(' ')[0], 24, 286, font, textPaint);

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.OpenWrite(path);
        data.SaveTo(fs);
    }

    private static void RunFfmpeg(string args)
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
            proc?.WaitForExit(15000);
        }
        catch
        {
        }
    }
}
