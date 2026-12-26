using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Screenbox.Core.Enums;
using Screenbox.Core.Models;

namespace Screenbox.Core.Playback;

public sealed class ValueChangedEventArgs<T>(T newValue, T oldValue) : EventArgs
{
    public T NewValue { get; } = newValue;
    public T OldValue { get; } = oldValue;
}

public abstract record MediaTrack(int Id, string Label, string Language)
{
    public override string ToString() => string.IsNullOrWhiteSpace(Label) ? Language : Label;
}

public sealed record AudioTrack(int Id, string Label, string Language) : MediaTrack(Id, Label, Language);

public sealed record VideoTrack(int Id, string Label, string Language, uint Width = 0, uint Height = 0)
    : MediaTrack(Id, Label, Language);

public sealed record SubtitleTrack(int Id, string Label, string Language, bool IsExternal = false)
    : MediaTrack(Id, Label, Language);

public interface ITrackList<out T> : IReadOnlyList<T>, INotifyCollectionChanged
{
    int SelectedIndex { get; set; }
    event EventHandler<int>? SelectedIndexChanged;
}

public interface IPlaybackItem : IDisposable
{
    event EventHandler? ChaptersChanged;
    MediaSources.IMediaSource Source { get; }
    ITrackList<AudioTrack> AudioTracks { get; }
    ITrackList<VideoTrack> VideoTracks { get; }
    ITrackList<SubtitleTrack> SubtitleTracks { get; }
    IReadOnlyList<ChapterCue> Chapters { get; }
    bool IsParsed { get; }
}

/// <summary>
/// Engine-neutral media player abstraction (ADR-0002).
/// </summary>
public interface IMediaPlayer
{
    event EventHandler? MediaEnded;
    event EventHandler<string?>? MediaFailed;
    event EventHandler? MediaOpened;
    event EventHandler? IsMutedChanged;
    event EventHandler? VolumeChanged;
    event EventHandler<ValueChangedEventArgs<IPlaybackItem?>>? PlaybackItemChanged;
    event EventHandler<double>? BufferingProgressChanged;
    event EventHandler<ValueChangedEventArgs<TimeSpan>>? NaturalDurationChanged;
    event EventHandler? NaturalVideoSizeChanged;
    event EventHandler? CanSeekChanged;
    event EventHandler<ValueChangedEventArgs<TimeSpan>>? PositionChanged;
    event EventHandler<ValueChangedEventArgs<ChapterCue?>>? ChapterChanged;
    event EventHandler<ValueChangedEventArgs<MediaPlaybackState>>? PlaybackStateChanged;
    event EventHandler<ValueChangedEventArgs<double>>? PlaybackRateChanged;
    event EventHandler<ValueChangedEventArgs<double>>? AudioDelayChanged;
    event EventHandler<ValueChangedEventArgs<double>>? SubtitleDelayChanged;

    bool CanPause { get; }
    bool CanSeek { get; }
    bool IsMuted { get; set; }
    bool IsLoopingEnabled { get; set; }
    string? AudioDeviceId { get; set; }
    MediaPlaybackState PlaybackState { get; }
    double BufferingProgress { get; }
    uint NaturalVideoHeight { get; }
    uint NaturalVideoWidth { get; }
    TimeSpan Position { get; set; }
    TimeSpan NaturalDuration { get; }
    ChapterCue? Chapter { get; }
    double PlaybackRate { get; set; }
    double AudioDelay { get; set; }
    double SubtitleDelay { get; set; }
    double Volume { get; set; }
    IPlaybackItem? PlaybackItem { get; set; }

    void Close();
    void Play();
    void Pause();
    void Stop();
    void StepForwardOneFrame();
    void AddSubtitle(string filePath, bool select = true);
    bool NextChapter();
    bool PreviousChapter();
    void SeekToChapter(ChapterCue chapter);
    bool TryTakeSnapshot(string destinationFolderPath, uint width = 0, uint height = 0);
    IReadOnlyList<AudioDeviceInfo> GetAudioDevices();
    object? NativePlayer { get; }
}
