using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Services;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core.Coordinators;

public sealed partial class LibraryCoordinator : ObservableObject
{
    private readonly ILibraryService _libraryService;
    private readonly IMediaThumbnailService _thumbnailService;
    private readonly IPlaylistService _playlistService;
    private readonly IPlaylistThumbnailService _playlistThumbnailService;
    private readonly IDatabaseService _database;
    private readonly IDispatcherService _dispatcher;
    private readonly MediaViewModelFactory _vmFactory;

    public ObservableCollection<MediaViewModel> Songs { get; } = [];
    public ObservableCollection<AlbumViewModel> Albums { get; } = [];
    public ObservableCollection<ArtistViewModel> Artists { get; } = [];
    public ObservableCollection<MediaViewModel> Videos { get; } = [];
    public ObservableCollection<string> VideoFolders { get; } = [];
    public ObservableCollection<string> MusicFolders { get; } = [];
    public ObservableCollection<PlaylistViewModel> Playlists { get; } = [];
    public ObservableCollection<RecentMediaItemViewModel> RecentItems { get; } = [];

    [ObservableProperty] private bool _isScanningMusic;
    [ObservableProperty] private bool _isScanningVideos;

    public LibraryCoordinator(
        ILibraryService libraryService,
        IMediaThumbnailService thumbnailService,
        IPlaylistService playlistService,
        IPlaylistThumbnailService playlistThumbnailService,
        IDatabaseService database,
        IDispatcherService dispatcher,
        MediaViewModelFactory vmFactory)
    {
        _libraryService = libraryService;
        _thumbnailService = thumbnailService;
        _playlistService = playlistService;
        _playlistThumbnailService = playlistThumbnailService;
        _database = database;
        _dispatcher = dispatcher;
        _vmFactory = vmFactory;

        WeakReferenceMessenger.Default.Register<RecentUpdatedMessage>(this, (_, _) => _ = RefreshRecentAsync());
        WeakReferenceMessenger.Default.Register<PlaylistsUpdatedMessage>(this, (_, _) => _ = RefreshPlaylistsAsync());
    }

    public async Task RefreshAllAsync()
    {
        await Task.WhenAll(
            RefreshRecentAsync(),
            RefreshPlaylistsAsync(),
            RefreshMusicFoldersAsync(),
            RefreshVideoFoldersAsync());

        _ = RefreshMusicAsync(useCache: true);
        _ = RefreshVideosAsync(useCache: true);
    }

    public async Task RefreshMusicFoldersAsync()
    {
        var folders = await _libraryService.GetMusicFoldersAsync();
        _dispatcher.Post(() =>
        {
            MusicFolders.Clear();
            foreach (var f in folders) MusicFolders.Add(f);
        });
    }

    public async Task RefreshVideoFoldersAsync()
    {
        var folders = await _libraryService.GetVideoFoldersAsync();
        _dispatcher.Post(() =>
        {
            VideoFolders.Clear();
            foreach (var f in folders) VideoFolders.Add(f);
        });
    }

    public async Task RefreshMusicAsync(bool useCache = true, CancellationToken ct = default)
    {
        if (IsScanningMusic) return;
        _dispatcher.Post(() => IsScanningMusic = true);
        try
        {
            var snapshot = await _libraryService.ScanMusicAsync(useCache, ct);
            var songVms = snapshot.Songs.Select(r => _vmFactory.GetOrCreate(r)).ToList();

            Dictionary<string, AlbumViewModel> albumMap = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, ArtistViewModel> artistMap = new(StringComparer.OrdinalIgnoreCase);

            foreach (var song in songVms)
            {
                string albumName = string.IsNullOrWhiteSpace(song.Album) ? "Unknown Album" : song.Album;
                string artistName = string.IsNullOrWhiteSpace(song.AlbumArtist)
                    ? (string.IsNullOrWhiteSpace(song.Artist) ? "Unknown Artist" : song.Artist)
                    : song.AlbumArtist;

                string albumKey = $"{albumName}|{artistName}";
                if (!albumMap.TryGetValue(albumKey, out var album))
                {
                    album = new AlbumViewModel(albumName, artistName, song.Year);
                    albumMap[albumKey] = album;
                }
                album.Songs.Add(song);

                if (!artistMap.TryGetValue(artistName, out var artist))
                {
                    artist = new ArtistViewModel(artistName);
                    artistMap[artistName] = artist;
                }
                artist.Songs.Add(song);
                if (!artist.Albums.Contains(album)) artist.Albums.Add(album);
            }

            var sortedAlbums = albumMap.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var sortedArtists = artistMap.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();

            _dispatcher.Post(() =>
            {
                Songs.Clear();
                foreach (var s in songVms) Songs.Add(s);
                Albums.Clear();
                foreach (var a in sortedAlbums) Albums.Add(a);
                Artists.Clear();
                foreach (var ar in sortedArtists) Artists.Add(ar);
            });

            WeakReferenceMessenger.Default.Send(new LibraryUpdatedMessage(MediaPlaybackType.Music));

            // Prefetch thumbnails in background (bounded)
            _ = Task.Run(async () =>
            {
                foreach (var album in sortedAlbums.Take(60))
                {
                    var first = album.Songs.FirstOrDefault();
                    if (first is null) continue;
                    await first.LoadThumbnailAsync(_thumbnailService, 256, ct);
                    if (first.ThumbnailBytes is { Length: > 0 })
                    {
                        _dispatcher.Post(() =>
                        {
                            album.ThumbnailBytes = first.ThumbnailBytes;
                            album.ThumbnailPath = first.ThumbnailPath;
                        });
                    }
                }
                foreach (var artist in sortedArtists.Take(60))
                {
                    var firstThumb = artist.Albums.FirstOrDefault(a => a.ThumbnailBytes is { Length: > 0 })?.ThumbnailBytes;
                    if (firstThumb is not null)
                        _dispatcher.Post(() => artist.ThumbnailBytes = firstThumb);
                }
            }, ct);
        }
        finally
        {
            _dispatcher.Post(() => IsScanningMusic = false);
        }
    }

    public async Task RefreshVideosAsync(bool useCache = true, CancellationToken ct = default)
    {
        if (IsScanningVideos) return;
        _dispatcher.Post(() => IsScanningVideos = true);
        try
        {
            var snapshot = await _libraryService.ScanVideosAsync(useCache, ct);
            var videoVms = snapshot.Videos.Select(r => _vmFactory.GetOrCreate(r)).ToList();

            _dispatcher.Post(() =>
            {
                Videos.Clear();
                foreach (var v in videoVms) Videos.Add(v);
                VideoFolders.Clear();
                foreach (var f in snapshot.Folders) VideoFolders.Add(f);
            });

            WeakReferenceMessenger.Default.Send(new LibraryUpdatedMessage(MediaPlaybackType.Video));

            _ = Task.Run(async () =>
            {
                foreach (var v in videoVms.Take(40))
                {
                    await v.LoadThumbnailAsync(_thumbnailService, 384, ct);
                }
            }, ct);
        }
        finally
        {
            _dispatcher.Post(() => IsScanningVideos = false);
        }
    }

    public async Task RefreshRecentAsync()
    {
        var entries = await _database.GetRecentEntriesAsync(50);
        List<RecentMediaItemViewModel> vms = [];
        foreach (var entry in entries)
        {
            var media = _vmFactory.GetOrCreate(entry.SourceId, entry.Title);
            if (!string.IsNullOrWhiteSpace(entry.Title) && media.Title == System.IO.Path.GetFileNameWithoutExtension(media.FileName))
                media.Title = entry.Title;
            vms.Add(new RecentMediaItemViewModel(entry, media));
        }

        _dispatcher.Post(() =>
        {
            RecentItems.Clear();
            foreach (var vm in vms) RecentItems.Add(vm);
        });

        _ = Task.Run(async () =>
        {
            foreach (var vm in vms.Take(24))
            {
                await vm.Media.LoadThumbnailAsync(_thumbnailService, 384);
            }
        });
    }

    public async Task RefreshPlaylistsAsync()
    {
        var models = await _playlistService.GetPlaylistsAsync();
        List<PlaylistViewModel> vms = [];
        foreach (var model in models)
        {
            var vm = new PlaylistViewModel(model);
            var items = await _playlistService.GetPlaylistItemsAsync(model.Id);
            vm.ItemCount = items.Count;
            vm.ThumbnailBytes = await _playlistThumbnailService.ReadThumbnailAsync(model.Id);
            if (vm.ThumbnailBytes is null && items.Count > 0)
            {
                var thumbItems = items.Select(i => new PlaylistThumbnailItem(i.Path, Helpers.FilesHelpers.GetMediaTypeForLocation(i.Path))).ToList();
                vm.ThumbnailBytes = await _playlistThumbnailService.BuildAndCacheThumbnailAsync(model.Id, thumbItems);
            }
            vms.Add(vm);
        }

        _dispatcher.Post(() =>
        {
            Playlists.Clear();
            foreach (var vm in vms) Playlists.Add(vm);
        });
    }
}
