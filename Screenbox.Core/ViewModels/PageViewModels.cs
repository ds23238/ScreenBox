using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly LibraryCoordinator _library;
    private readonly PlayQueueCoordinator _queue;
    private readonly IFilePickerService _filePicker;
    private readonly IDatabaseService _database;
    private readonly IFilesService _filesService;
    private readonly SettingsContext _settings;

    public ObservableCollection<RecentMediaItemViewModel> RecentItems => _library.RecentItems;
    public bool ShowRecent => _settings.ShowRecent;
    public bool HasRecent => RecentItems.Count > 0;

    public HomeViewModel(
        LibraryCoordinator library,
        PlayQueueCoordinator queue,
        IFilePickerService filePicker,
        IDatabaseService database,
        IFilesService filesService,
        SettingsContext settings)
    {
        _library = library;
        _queue = queue;
        _filePicker = filePicker;
        _database = database;
        _filesService = filesService;
        _settings = settings;
        RecentItems.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecent));
    }

    [RelayCommand]
    private async Task OpenFilesAsync()
    {
        var files = await _filePicker.PickMediaFilesAsync(allowMultiple: true);
        if (files.Count > 0)
            await _queue.PlayFilesAsync(files, enqueueNeighbors: files.Count == 1);
    }

    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Open folder");
        if (string.IsNullOrEmpty(folder)) return;
        var items = _filesService.ListDirectory(folder, includeUnsupportedFiles: false)
            .Where(i => !i.IsDirectory)
            .Select(i => i.Path)
            .ToList();
        if (items.Count > 0)
            await _queue.PlayFilesAsync(items);
    }

    [RelayCommand]
    private void PlayRecent(RecentMediaItemViewModel? item)
    {
        if (item is null) return;
        _queue.PlayMedia(item.Media, replaceQueue: true, showPlayerIfVideo: true);
    }

    [RelayCommand]
    private void PlayNext(MediaViewModel? media)
    {
        if (media is not null) _queue.Enqueue([media], playNext: true);
    }

    [RelayCommand]
    private void AddToQueue(MediaViewModel? media)
    {
        if (media is not null) _queue.Enqueue([media], playNext: false);
    }

    [RelayCommand]
    private async Task RemoveRecentAsync(RecentMediaItemViewModel? item)
    {
        if (item is null) return;
        await _database.RemoveRecentEntryAsync(item.Entry.Id);
        await _library.RefreshRecentAsync();
    }

    [RelayCommand]
    private async Task ClearRecentAsync()
    {
        await _database.ClearRecentEntriesAsync();
        await _library.RefreshRecentAsync();
    }

    [RelayCommand]
    private async Task OpenInFileManagerAsync(MediaViewModel? media)
    {
        if (media is { IsFile: true })
            await _filesService.OpenFileLocationAsync(media.FilePath);
    }
}

public sealed partial class LibraryPagesViewModel : ObservableObject
{
    public LibraryCoordinator Library { get; }
    public PlayQueueCoordinator Queue { get; }
    public IPlaylistService PlaylistService { get; }
    public IFilesService FilesService { get; }
    public IFilePickerService FilePicker { get; }
    public MediaViewModelFactory VmFactory { get; }

    public ObservableCollection<StorageItemInfo> FolderItems { get; } = [];
    public ObservableCollection<PlaylistItemViewModel> SelectedPlaylistItems { get; } = [];
    public ObservableCollection<StorageItemInfo> Drives { get; } = [];

    [ObservableProperty] private string _currentFolderPath = string.Empty;
    [ObservableProperty] private AlbumViewModel? _selectedAlbum;
    [ObservableProperty] private ArtistViewModel? _selectedArtist;
    [ObservableProperty] private PlaylistViewModel? _selectedPlaylist;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private SongSortOrder _songSortOrder = SongSortOrder.Title;

    public ObservableCollection<MediaViewModel> SearchSongs { get; } = [];
    public ObservableCollection<AlbumViewModel> SearchAlbums { get; } = [];
    public ObservableCollection<ArtistViewModel> SearchArtists { get; } = [];
    public ObservableCollection<MediaViewModel> SearchVideos { get; } = [];
    public ObservableCollection<PlaylistViewModel> SearchPlaylists { get; } = [];

    public LibraryPagesViewModel(
        LibraryCoordinator library,
        PlayQueueCoordinator queue,
        IPlaylistService playlistService,
        IFilesService filesService,
        IFilePickerService filePicker,
        MediaViewModelFactory vmFactory)
    {
        Library = library;
        Queue = queue;
        PlaylistService = playlistService;
        FilesService = filesService;
        FilePicker = filePicker;
        VmFactory = vmFactory;
        RefreshDrives();
    }

    public void RefreshDrives()
    {
        Drives.Clear();
        foreach (var d in FilesService.GetRemovableAndUserDrives())
            Drives.Add(d);
    }

    public void LoadFolder(string path)
    {
        CurrentFolderPath = path;
        FolderItems.Clear();
        foreach (var item in FilesService.ListDirectory(path, includeUnsupportedFiles: false))
            FolderItems.Add(item);
    }

    public async Task LoadFolderAsync(string path)
    {
        CurrentFolderPath = path;
        var items = await Task.Run(() => FilesService.ListDirectory(path, includeUnsupportedFiles: false));
        if (!string.Equals(CurrentFolderPath, path, StringComparison.Ordinal))
            return;

        FolderItems.Clear();
        foreach (var item in items)
            FolderItems.Add(item);
    }

    public async Task LoadPlaylistAsync(PlaylistViewModel playlist)
    {
        SelectedPlaylist = playlist;
        SelectedPlaylistItems.Clear();
        var records = await PlaylistService.GetPlaylistItemsAsync(playlist.Id);
        foreach (var r in records)
        {
            SelectedPlaylistItems.Add(new PlaylistItemViewModel(r.Id, VmFactory.GetOrCreate(r.Path)));
        }
    }

    public void ExecuteSearch(string query)
    {
        SearchQuery = query.Trim();
        SearchSongs.Clear();
        SearchAlbums.Clear();
        SearchArtists.Clear();
        SearchVideos.Clear();
        SearchPlaylists.Clear();

        if (string.IsNullOrWhiteSpace(SearchQuery)) return;
        string q = SearchQuery;

        foreach (var s in Library.Songs.Where(s =>
            s.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            s.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            s.Album.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(40))
            SearchSongs.Add(s);

        foreach (var a in Library.Albums.Where(a =>
            a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            a.Artist.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(20))
            SearchAlbums.Add(a);

        foreach (var ar in Library.Artists.Where(ar =>
            ar.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(20))
            SearchArtists.Add(ar);

        foreach (var v in Library.Videos.Where(v =>
            v.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            v.FileName.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(40))
            SearchVideos.Add(v);

        foreach (var p in Library.Playlists.Where(p =>
            p.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(20))
            SearchPlaylists.Add(p);
    }

    [RelayCommand]
    private void PlayMedia(MediaViewModel? media)
    {
        if (media is not null) Queue.PlayMedia(media, replaceQueue: true, showPlayerIfVideo: true);
    }

    [RelayCommand]
    private void PlayAllSongs()
    {
        if (Library.Songs.Count > 0) Queue.ReplaceQueue(Library.Songs.ToList(), 0, false);
    }

    [RelayCommand]
    private void ShuffleAllSongs()
    {
        if (Library.Songs.Count == 0) return;
        Queue.IsShuffleEnabled = true;
        Queue.ReplaceQueue(Library.Songs.ToList(), Random.Shared.Next(Library.Songs.Count), false);
    }

    [RelayCommand]
    private void PlayAlbum(AlbumViewModel? album)
    {
        if (album is { Songs.Count: > 0 }) Queue.ReplaceQueue(album.Songs.ToList(), 0, false);
    }

    [RelayCommand]
    private void PlayPlaylist()
    {
        if (SelectedPlaylistItems.Count > 0)
            Queue.ReplaceQueue(SelectedPlaylistItems.Select(i => i.Media).ToList(), 0, false);
    }

    [RelayCommand]
    private async Task OpenFolderItemAsync(StorageItemInfo? item)
    {
        if (item is null) return;
        if (item.IsDirectory)
        {
            LoadFolder(item.Path);
        }
        else
        {
            await Queue.PlayFilesAsync([item.Path], enqueueNeighbors: true);
        }
    }

    [RelayCommand]
    private void NavigateParentFolder()
    {
        if (string.IsNullOrEmpty(CurrentFolderPath)) return;
        string? parent = Directory.GetParent(CurrentFolderPath)?.FullName;
        if (!string.IsNullOrEmpty(parent)) LoadFolder(parent);
    }

    [RelayCommand]
    private async Task CreatePlaylistAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        await PlaylistService.CreatePlaylistAsync(name);
        await Library.RefreshPlaylistsAsync();
    }

    [RelayCommand]
    private async Task DeleteSelectedPlaylistAsync()
    {
        if (SelectedPlaylist is null) return;
        await PlaylistService.DeletePlaylistAsync(SelectedPlaylist.Id);
        SelectedPlaylist = null;
        SelectedPlaylistItems.Clear();
        await Library.RefreshPlaylistsAsync();
    }

    [RelayCommand]
    private async Task RemovePlaylistItemAsync(PlaylistItemViewModel? item)
    {
        if (item is null || SelectedPlaylist is null) return;
        await PlaylistService.RemoveItemAsync(SelectedPlaylist.Id, item.ItemId);
        SelectedPlaylistItems.Remove(item);
        SelectedPlaylist.ItemCount = SelectedPlaylistItems.Count;
    }

    [RelayCommand]
    private async Task ExportSelectedPlaylistAsync()
    {
        if (SelectedPlaylist is null) return;
        string? path = await FilePicker.PickSaveFileAsync(SelectedPlaylist.DisplayName + ".m3u8", ".m3u8", "M3U8 Playlist");
        if (!string.IsNullOrEmpty(path))
        {
            await PlaylistService.ExportM3uAsync(SelectedPlaylist.Id, path);
            WeakReferenceMessenger.Default.Send(new NotificationMessage("Playlist exported", path, NotificationLevel.Success));
        }
    }
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsContext _settings;
    private readonly LibraryCoordinator _library;
    private readonly ILibraryService _libraryService;
    private readonly IFilePickerService _filePicker;
    private readonly IResourceService _resources;
    private readonly PlayerContext _playerContext;

    public ObservableCollection<string> MusicFolders => _library.MusicFolders;
    public ObservableCollection<string> VideoFolders => _library.VideoFolders;
    public ObservableCollection<AudioDeviceInfo> AudioDevices { get; } = [];
    public IReadOnlyList<string> AvailableLanguages => _resources.AvailableLanguages;

    public SettingsViewModel(
        SettingsContext settings,
        LibraryCoordinator library,
        ILibraryService libraryService,
        IFilePickerService filePicker,
        IResourceService resources,
        PlayerContext playerContext)
    {
        _settings = settings;
        _library = library;
        _libraryService = libraryService;
        _filePicker = filePicker;
        _resources = resources;
        _playerContext = playerContext;
        RefreshAudioDevices();
    }

    public ThemeOption Theme
    {
        get => _settings.Theme;
        set
        {
            if (_settings.Theme != value)
            {
                _settings.Theme = value;
                OnPropertyChanged();
                WeakReferenceMessenger.Default.Send(new ThemeChangedMessage(value));
            }
        }
    }

    public string AppLanguage
    {
        get => string.IsNullOrEmpty(_settings.AppLanguage) ? _resources.CurrentLanguage : _settings.AppLanguage;
        set
        {
            _settings.AppLanguage = value;
            _resources.SetLanguage(value);
            OnPropertyChanged();
            WeakReferenceMessenger.Default.Send(new LanguageChangedMessage(value));
        }
    }

    public bool ShowRecent { get => _settings.ShowRecent; set { _settings.ShowRecent = value; OnPropertyChanged(); } }
    public bool EnqueueAllFilesInFolder { get => _settings.EnqueueAllFilesInFolder; set { _settings.EnqueueAllFilesInFolder = value; OnPropertyChanged(); } }
    public bool RestorePlaybackPosition { get => _settings.RestorePlaybackPosition; set { _settings.RestorePlaybackPosition = value; OnPropertyChanged(); } }
    public bool AutoLoadSubtitles { get => _settings.AutoLoadSubtitles; set { _settings.AutoLoadSubtitles = value; OnPropertyChanged(); } }
    public string PreferredSubtitleLanguages { get => _settings.PreferredSubtitleLanguages; set { _settings.PreferredSubtitleLanguages = value; OnPropertyChanged(); } }
    public bool AllowMultipleWindows { get => _settings.AllowMultipleWindows; set { _settings.AllowMultipleWindows = value; OnPropertyChanged(); } }
    public bool EnableHardwareDecoding { get => _settings.EnableHardwareDecoding; set { _settings.EnableHardwareDecoding = value; OnPropertyChanged(); } }
    public string GlobalVlcArguments { get => _settings.GlobalVlcArguments; set { _settings.GlobalVlcArguments = value; OnPropertyChanged(); } }
    public string FrameCaptureFolder { get => _settings.FrameCaptureFolder; set { _settings.FrameCaptureFolder = value; OnPropertyChanged(); } }

    public string SelectedAudioDeviceId
    {
        get => _settings.AudioOutputDeviceId;
        set
        {
            _settings.AudioOutputDeviceId = value;
            if (_playerContext.MediaPlayer is { } p && !string.IsNullOrEmpty(value))
                p.AudioDeviceId = value;
            OnPropertyChanged();
        }
    }

    public void RefreshAudioDevices()
    {
        AudioDevices.Clear();
        AudioDevices.Add(new AudioDeviceInfo(string.Empty, "System default"));
        if (_playerContext.MediaPlayer is { } p)
        {
            foreach (var d in p.GetAudioDevices())
                AudioDevices.Add(d);
        }
    }

    [RelayCommand]
    private async Task AddMusicFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Add music folder");
        if (string.IsNullOrEmpty(folder)) return;
        await _libraryService.AddMusicFolderAsync(folder);
        await _library.RefreshMusicFoldersAsync();
        await _library.RefreshMusicAsync(useCache: false);
    }

    [RelayCommand]
    private async Task RemoveMusicFolderAsync(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;
        await _libraryService.RemoveMusicFolderAsync(folder);
        await _library.RefreshMusicFoldersAsync();
        await _library.RefreshMusicAsync(useCache: false);
    }

    [RelayCommand]
    private async Task AddVideoFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Add video folder");
        if (string.IsNullOrEmpty(folder)) return;
        await _libraryService.AddVideoFolderAsync(folder);
        await _library.RefreshVideoFoldersAsync();
        await _library.RefreshVideosAsync(useCache: false);
    }

    [RelayCommand]
    private async Task RemoveVideoFolderAsync(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;
        await _libraryService.RemoveVideoFolderAsync(folder);
        await _library.RefreshVideoFoldersAsync();
        await _library.RefreshVideosAsync(useCache: false);
    }

    [RelayCommand]
    private async Task PickFrameCaptureFolderAsync()
    {
        string? folder = await _filePicker.PickFolderAsync("Choose snapshot folder");
        if (!string.IsNullOrEmpty(folder))
            FrameCaptureFolder = folder;
    }

    [RelayCommand]
    private async Task RescanLibrariesAsync()
    {
        await _library.RefreshMusicAsync(useCache: false);
        await _library.RefreshVideosAsync(useCache: false);
        WeakReferenceMessenger.Default.Send(new NotificationMessage("Library refreshed", "Music and video folders were rescanned.", NotificationLevel.Success));
    }
}
