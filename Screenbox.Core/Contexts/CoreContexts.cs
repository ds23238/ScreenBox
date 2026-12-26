using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Screenbox.Core.Enums;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;
using Screenbox.Core.Services;

namespace Screenbox.Core.Contexts;

public sealed partial class PlayerContext : ObservableObject
{
    [ObservableProperty]
    private IMediaPlayer? _mediaPlayer;

    [ObservableProperty]
    private PlayerVisibilityState _visibility = PlayerVisibilityState.Hidden;

    [ObservableProperty]
    private AspectRatioMode _aspectRatioMode = AspectRatioMode.Auto;

    [ObservableProperty]
    private VideoTransform _videoTransform = VideoTransform.None;

    [ObservableProperty]
    private bool _isAudioOnly = true;

    [ObservableProperty]
    private bool _hasActiveMedia;

    [ObservableProperty]
    private MediaPlaybackState _playbackState = MediaPlaybackState.None;
}

public sealed partial class WindowContext : ObservableObject
{
    [ObservableProperty]
    private WindowViewMode _viewMode = WindowViewMode.Default;

    [ObservableProperty]
    private bool _isFullScreen;

    [ObservableProperty]
    private bool _isCompactOverlay;
}

public sealed partial class CastContext : ObservableObject
{
    public ObservableCollection<RendererInfo> Renderers { get; } = [];

    [ObservableProperty]
    private RendererInfo? _activeRenderer;

    [ObservableProperty]
    private bool _isDiscovering;
}

public sealed partial class SettingsContext : ObservableObject
{
    private readonly ISettingsStorage _storage;

    public SettingsContext(ISettingsStorage storage)
    {
        _storage = storage;
    }

    public ThemeOption Theme
    {
        get => (ThemeOption)_storage.GetValue("General/Theme", (int)ThemeOption.Dark);
        set
        {
            if (Theme != value)
            {
                _storage.SetValue("General/Theme", (int)value);
                OnPropertyChanged();
            }
        }
    }

    public string AppLanguage
    {
        get => _storage.GetValue("General/Language", string.Empty);
        set
        {
            if (AppLanguage != value)
            {
                _storage.SetValue("General/Language", value ?? string.Empty);
                OnPropertyChanged();
            }
        }
    }

    public bool ShowRecent
    {
        get => _storage.GetValue("General/ShowRecent", true);
        set
        {
            if (ShowRecent != value)
            {
                _storage.SetValue("General/ShowRecent", value);
                OnPropertyChanged();
            }
        }
    }

    public bool EnqueueAllFilesInFolder
    {
        get => _storage.GetValue("Playback/EnqueueAllInFolder", true);
        set
        {
            if (EnqueueAllFilesInFolder != value)
            {
                _storage.SetValue("Playback/EnqueueAllInFolder", value);
                OnPropertyChanged();
            }
        }
    }

    public bool RestorePlaybackPosition
    {
        get => _storage.GetValue("Playback/RestorePosition", true);
        set
        {
            if (RestorePlaybackPosition != value)
            {
                _storage.SetValue("Playback/RestorePosition", value);
                OnPropertyChanged();
            }
        }
    }

    public bool AutoLoadSubtitles
    {
        get => _storage.GetValue("Playback/AutoLoadSubtitles", true);
        set
        {
            if (AutoLoadSubtitles != value)
            {
                _storage.SetValue("Playback/AutoLoadSubtitles", value);
                OnPropertyChanged();
            }
        }
    }

    public string PreferredSubtitleLanguages
    {
        get => _storage.GetValue("Playback/PreferredSubtitleLanguages", "de,en");
        set
        {
            if (PreferredSubtitleLanguages != value)
            {
                _storage.SetValue("Playback/PreferredSubtitleLanguages", value ?? string.Empty);
                OnPropertyChanged();
            }
        }
    }

    public double Volume
    {
        get => Math.Clamp(_storage.GetValue("Player/Volume", 1.0), 0.0, 1.5);
        set
        {
            double clamped = Math.Clamp(value, 0.0, 1.5);
            if (Math.Abs(Volume - clamped) > 0.001)
            {
                _storage.SetValue("Player/Volume", clamped);
                OnPropertyChanged();
            }
        }
    }

    public bool IsMuted
    {
        get => _storage.GetValue("Player/IsMuted", false);
        set
        {
            if (IsMuted != value)
            {
                _storage.SetValue("Player/IsMuted", value);
                OnPropertyChanged();
            }
        }
    }

    public bool IsShuffleEnabled
    {
        get => _storage.GetValue("Player/Shuffle", false);
        set
        {
            if (IsShuffleEnabled != value)
            {
                _storage.SetValue("Player/Shuffle", value);
                OnPropertyChanged();
            }
        }
    }

    public MediaPlaybackAutoRepeatMode RepeatMode
    {
        get => (MediaPlaybackAutoRepeatMode)_storage.GetValue("Player/RepeatMode", (int)MediaPlaybackAutoRepeatMode.None);
        set
        {
            if (RepeatMode != value)
            {
                _storage.SetValue("Player/RepeatMode", (int)value);
                OnPropertyChanged();
            }
        }
    }

    public string AudioOutputDeviceId
    {
        get => _storage.GetValue("Player/AudioDeviceId", string.Empty);
        set
        {
            if (AudioOutputDeviceId != value)
            {
                _storage.SetValue("Player/AudioDeviceId", value ?? string.Empty);
                OnPropertyChanged();
            }
        }
    }

    public string FrameCaptureFolder
    {
        get => _storage.GetValue("Player/FrameCaptureFolder", string.Empty);
        set
        {
            if (FrameCaptureFolder != value)
            {
                _storage.SetValue("Player/FrameCaptureFolder", value ?? string.Empty);
                OnPropertyChanged();
            }
        }
    }

    public bool AllowMultipleWindows
    {
        get => _storage.GetValue("General/AllowMultipleWindows", false);
        set
        {
            if (AllowMultipleWindows != value)
            {
                _storage.SetValue("General/AllowMultipleWindows", value);
                OnPropertyChanged();
            }
        }
    }

    public string GlobalVlcArguments
    {
        get => _storage.GetValue("Advanced/VlcArguments", string.Empty);
        set
        {
            if (GlobalVlcArguments != value)
            {
                _storage.SetValue("Advanced/VlcArguments", value ?? string.Empty);
                OnPropertyChanged();
            }
        }
    }

    public bool EnableHardwareDecoding
    {
        get => _storage.GetValue("Advanced/HardwareDecoding", true);
        set
        {
            if (EnableHardwareDecoding != value)
            {
                _storage.SetValue("Advanced/HardwareDecoding", value);
                OnPropertyChanged();
            }
        }
    }
}
