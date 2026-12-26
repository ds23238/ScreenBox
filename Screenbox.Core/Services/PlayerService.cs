using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Contexts;
using Screenbox.Core.Enums;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;

namespace Screenbox.Core.Services;

public sealed class PlayerService : IPlayerService
{
    private static bool _coreInitialized;
    private static readonly object _initLock = new();

    private readonly SettingsContext _settings;
    private readonly ILogger<PlayerService> _logger;

    public PlayerService(SettingsContext settings, ILogger<PlayerService> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public IMediaPlayer Initialize(string[]? additionalOptions = null)
    {
        lock (_initLock)
        {
            if (!_coreInitialized)
            {
                string? libvlcDir = null;
                if (OperatingSystem.IsWindows())
                {
                    string arch = RuntimeInformation.ProcessArchitecture switch
                    {
                        Architecture.Arm64 => "win-arm64",
                        Architecture.X86 => "win-x86",
                        _ => "win-x64"
                    };
                    string candidate = Path.Combine(AppContext.BaseDirectory, "libvlc", arch);
                    if (Directory.Exists(candidate))
                        libvlcDir = candidate;
                }

                LibVLCSharp.Shared.Core.Initialize(libvlcDir);
                _coreInitialized = true;
            }
        }

        List<string> args =
        [
            "--no-video-title-show",
            "--no-osd",
            "--verbose=0",
            "--avcodec-hw=none"
        ];

        if (!string.IsNullOrWhiteSpace(_settings.GlobalVlcArguments))
        {
            args.AddRange(_settings.GlobalVlcArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        if (additionalOptions is { Length: > 0 })
        {
            args.AddRange(additionalOptions);
        }

        _logger.LogInformation("Initializing LibVLC with options: {Options}", string.Join(' ', args));
        LibVLC libVlc = new(args.ToArray());
        return new VlcMediaPlayer(libVlc);
    }

    public IPlaybackItem CreatePlaybackItem(IMediaPlayer player, IMediaSource source, params string[] options)
    {
        if (player is not VlcMediaPlayer vlcPlayer)
            throw new NotSupportedException("Only VlcMediaPlayer is supported.");

        Media media = source switch
        {
            IFileMediaSource fileSource => new Media(vlcPlayer.LibVlc, fileSource.Path, FromType.FromPath, options),
            IUriMediaSource uriSource => new Media(vlcPlayer.LibVlc, uriSource.Uri, options),
            _ => throw new ArgumentOutOfRangeException(nameof(source), $"Unsupported source type: {source.GetType().Name}")
        };

        return new VlcPlaybackItem(source, media, m => m.Dispose());
    }

    public void DisposePlayer(IMediaPlayer player)
    {
        if (player is VlcMediaPlayer vlcPlayer)
        {
            vlcPlayer.Dispose();
            vlcPlayer.LibVlc.Dispose();
        }
    }
}

public sealed class VlcMetadataService : IPlaybackMetadataService
{
    public async Task<MediaInfo?> GetMediaInfoAsync(IPlaybackItem item, CancellationToken cancellationToken = default)
    {
        if (item is not VlcPlaybackItem vlcItem || vlcItem.IsDisposed || cancellationToken.IsCancellationRequested)
            return null;

        if (!vlcItem.IsAttachedToPlayer && !vlcItem.IsParsed)
        {
            try
            {
                await vlcItem.Media.Parse(MediaParseOptions.ParseLocal, timeout: 3000, cancellationToken: cancellationToken);
            }
            catch
            {
                // Ignore parse timeout/errors/cancellation
            }
        }
        else
        {
            // Avoid calling Media.Parse() on a Media currently active/disposing in LibVLC —
            // concurrent parse + rapid track skip causes native SIGSEGV on Linux.
            for (int i = 0; i < 6 && !vlcItem.IsParsed && !vlcItem.IsDisposed; i++)
            {
                try
                {
                    await Task.Delay(50, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
        }

        if (cancellationToken.IsCancellationRequested || vlcItem.IsDisposed)
            return null;

        return vlcItem.WithMedia(media =>
        {
            var tracks = media.Tracks ?? [];
            var videoTrack = tracks.Cast<LibVLCSharp.Shared.MediaTrack?>().FirstOrDefault(t => t!.Value.TrackType == TrackType.Video);
            var audioTrack = tracks.Cast<LibVLCSharp.Shared.MediaTrack?>().FirstOrDefault(t => t!.Value.TrackType == TrackType.Audio);
            TimeSpan duration = TimeSpan.FromMilliseconds(Math.Max(0, media.Duration));
            bool isVideo = videoTrack.HasValue;

            return new MediaInfo
            {
                MediaType = isVideo ? MediaPlaybackType.Video : MediaPlaybackType.Music,
                Title = media.Meta(MetadataType.Title) ?? vlcItem.Source.Name,
                Music = new MusicInfo
                {
                    Title = media.Meta(MetadataType.Title) ?? vlcItem.Source.Name,
                    Artist = media.Meta(MetadataType.Artist) ?? string.Empty,
                    Album = media.Meta(MetadataType.Album) ?? string.Empty,
                    Genre = media.Meta(MetadataType.Genre) ?? string.Empty,
                    Duration = duration,
                    Bitrate = audioTrack?.Bitrate ?? 0
                },
                Video = new VideoInfo
                {
                    Title = media.Meta(MetadataType.Title) ?? vlcItem.Source.Name,
                    Duration = duration,
                    Width = videoTrack?.Data.Video.Width ?? 0,
                    Height = videoTrack?.Data.Video.Height ?? 0,
                    Bitrate = videoTrack?.Bitrate ?? 0,
                    FrameRate = videoTrack is { } vt && vt.Data.Video.FrameRateDen > 0
                        ? (double)vt.Data.Video.FrameRateNum / vt.Data.Video.FrameRateDen
                        : 0,
                    VideoCodec = videoTrack is { Codec: > 0 } vc ? FourCcToString(vc.Codec) : string.Empty,
                    AudioCodec = audioTrack is { Codec: > 0 } ac ? FourCcToString(ac.Codec) : string.Empty
                }
            };
        });
    }

    private static string FourCcToString(uint fourcc)
    {
        char[] chars =
        [
            (char)(fourcc & 0xFF),
            (char)((fourcc >> 8) & 0xFF),
            (char)((fourcc >> 16) & 0xFF),
            (char)((fourcc >> 24) & 0xFF)
        ];
        return new string(chars).Trim('\0', ' ').ToUpperInvariant();
    }
}

public sealed class CastService : ICastService
{
    private readonly ILogger<CastService> _logger;
    private readonly Dictionary<string, RendererItem> _items = new(StringComparer.Ordinal);
    private readonly List<RendererInfo> _renderers = [];
    private RendererDiscoverer? _discoverer;

    public CastService(ILogger<CastService> logger)
    {
        _logger = logger;
    }

    public event EventHandler<IReadOnlyList<RendererInfo>>? RenderersChanged;
    public IReadOnlyList<RendererInfo> CurrentRenderers => _renderers;

    public void StartDiscovery(IMediaPlayer player)
    {
        StopDiscovery();
        if (player is not VlcMediaPlayer vlcPlayer) return;

        try
        {
            string serviceName = OperatingSystem.IsWindows() ? "microdns_renderer" : "microdns";
            _discoverer = new RendererDiscoverer(vlcPlayer.LibVlc, serviceName);
            _discoverer.ItemAdded += OnItemAdded;
            _discoverer.ItemDeleted += OnItemDeleted;
            _discoverer.Start();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Renderer discovery could not start.");
        }
    }

    public void StopDiscovery()
    {
        if (_discoverer is null) return;
        try
        {
            _discoverer.ItemAdded -= OnItemAdded;
            _discoverer.ItemDeleted -= OnItemDeleted;
            _discoverer.Stop();
            _discoverer.Dispose();
        }
        catch
        {
        }
        _discoverer = null;
        _items.Clear();
        _renderers.Clear();
    }

    public bool SetActiveRenderer(IMediaPlayer player, RendererInfo? renderer)
    {
        if (player is not VlcMediaPlayer vlcPlayer) return false;
        if (renderer is null)
            return vlcPlayer.VlcPlayer.SetRenderer(null);

        return _items.TryGetValue(renderer.Name, out RendererItem? item) && vlcPlayer.VlcPlayer.SetRenderer(item);
    }

    private void OnItemAdded(object? sender, RendererDiscovererItemAddedEventArgs e)
    {
        var item = e.RendererItem;
        if (_items.ContainsKey(item.Name)) return;
        _items[item.Name] = item;
        _renderers.Add(new RendererInfo(item.Name, item.Type ?? string.Empty, item.IconUri, item.CanRenderVideo, item.CanRenderAudio));
        RenderersChanged?.Invoke(this, _renderers.ToList());
    }

    private void OnItemDeleted(object? sender, RendererDiscovererItemDeletedEventArgs e)
    {
        string name = e.RendererItem.Name;
        _items.Remove(name);
        _renderers.RemoveAll(r => r.Name == name);
        RenderersChanged?.Invoke(this, _renderers.ToList());
    }
}
