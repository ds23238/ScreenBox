using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Enums;
using Screenbox.Core.Services;
using Tmds.DBus.Protocol;

namespace Screenbox.Platform;

/// <summary>
/// Linux MPRIS2 D-Bus service (org.mpris.MediaPlayer2.screenbox) replacing Windows SMTC.
/// Degrades gracefully to a no-op when no D-Bus session bus is available.
/// </summary>
public sealed class LinuxMprisService : ISystemMediaTransportControlsService
{
    private const string BusName = "org.mpris.MediaPlayer2.screenbox";
    private const string ObjectPath = "/org/mpris/MediaPlayer2";
    private const string RootInterface = "org.mpris.MediaPlayer2";
    private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    private readonly ILogger<LinuxMprisService> _logger;
    private DBusConnection? _connection;
    private bool _initialized;

    private string _title = string.Empty;
    private string _artist = string.Empty;
    private string _album = string.Empty;
    private string _artUrl = string.Empty;
    private long _lengthUs;
    private long _positionUs;
    private string _playbackStatus = "Stopped";
    private double _volume = 1.0;
    private bool _shuffle;
    private string _loopStatus = "None";

    public event EventHandler? PlayRequested;
    public event EventHandler? PauseRequested;
    public event EventHandler? PlayPauseRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? PreviousRequested;
    public event EventHandler? StopRequested;
    public event EventHandler<TimeSpan>? SeekRequested;

    public LinuxMprisService(ILogger<LinuxMprisService> logger)
    {
        _logger = logger;
    }

    public async Task InitializeAsync()
    {
        if (_initialized || !OperatingSystem.IsLinux()) return;
        _initialized = true;

        try
        {
            string? addr = DBusAddress.Session;
            if (string.IsNullOrEmpty(addr))
            {
                _logger.LogDebug("No D-Bus session bus detected; MPRIS2 disabled.");
                return;
            }

            _connection = new DBusConnection(addr);
            await _connection.ConnectAsync();
            _connection.AddMethodHandler(new MprisMethodHandler(this));
            await _connection.RequestNameAsync(BusName);
            _logger.LogInformation("Registered MPRIS2 D-Bus service '{BusName}'.", BusName);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "MPRIS2 D-Bus initialization failed; continuing without desktop media controls.");
            _connection?.Dispose();
            _connection = null;
        }
    }

    public Task UpdateDisplayAsync(string? title, string? artist, string? album, TimeSpan duration, string? artPath)
    {
        _title = title ?? string.Empty;
        _artist = artist ?? string.Empty;
        _album = album ?? string.Empty;
        _lengthUs = Math.Max(0, (long)(duration.TotalMilliseconds * 1000));
        _artUrl = !string.IsNullOrEmpty(artPath) && File.Exists(artPath)
            ? new Uri(artPath).AbsoluteUri
            : string.Empty;
        EmitPropertiesChanged("Metadata", BuildMetadataVariant());
        return Task.CompletedTask;
    }

    public void UpdatePlaybackPosition(TimeSpan position, TimeSpan duration)
    {
        _positionUs = Math.Max(0, (long)(position.TotalMilliseconds * 1000));
        _lengthUs = Math.Max(0, (long)(duration.TotalMilliseconds * 1000));
    }

    public void UpdatePlaybackStatus(MediaPlaybackState state)
    {
        _playbackStatus = state switch
        {
            MediaPlaybackState.Playing or MediaPlaybackState.Buffering or MediaPlaybackState.Opening => "Playing",
            MediaPlaybackState.Paused => "Paused",
            _ => "Stopped"
        };
        EmitPropertiesChanged("PlaybackStatus", VariantValue.String(_playbackStatus));
    }

    public void UpdateVolume(double volume)
    {
        _volume = Math.Clamp(volume, 0.0, 1.5);
        EmitPropertiesChanged("Volume", VariantValue.Double(_volume));
    }

    public void UpdateShuffleAndRepeat(bool shuffle, MediaPlaybackAutoRepeatMode repeatMode)
    {
        _shuffle = shuffle;
        _loopStatus = repeatMode switch
        {
            MediaPlaybackAutoRepeatMode.Track => "Track",
            MediaPlaybackAutoRepeatMode.List => "Playlist",
            _ => "None"
        };
        EmitPropertiesChanged("Shuffle", VariantValue.Bool(_shuffle));
        EmitPropertiesChanged("LoopStatus", VariantValue.String(_loopStatus));
    }

    private void EmitPropertiesChanged(string propertyName, VariantValue value)
    {
        if (_connection is null) return;
        try
        {
            MessageWriter writer = _connection.GetMessageWriter();
            writer.WriteSignalHeader(
                path: ObjectPath,
                @interface: PropertiesInterface,
                member: "PropertiesChanged",
                signature: "sa{sv}as");
            writer.WriteString(PlayerInterface);
            writer.WriteDictionary(new Dictionary<string, VariantValue> { [propertyName] = value });
            writer.WriteArray(Array.Empty<string>());
            _connection.TrySendMessage(writer.CreateMessage());
        }
        catch
        {
        }
    }

    private VariantValue BuildMetadataVariant()
    {
        var meta = new Dict<string, VariantValue>
        {
            ["mpris:trackid"] = VariantValue.ObjectPath(new ObjectPath("/org/mpris/MediaPlayer2/Track/Current")),
            ["xesam:title"] = VariantValue.String(_title)
        };

        if (!string.IsNullOrEmpty(_artist))
            meta["xesam:artist"] = VariantValue.Array(new[] { _artist });

        if (!string.IsNullOrEmpty(_album))
            meta["xesam:album"] = VariantValue.String(_album);

        if (_lengthUs > 0)
            meta["mpris:length"] = VariantValue.Int64(_lengthUs);

        if (!string.IsNullOrEmpty(_artUrl))
            meta["mpris:artUrl"] = VariantValue.String(_artUrl);

        return meta.AsVariantValue();
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
    }

    private sealed class MprisMethodHandler(LinuxMprisService owner) : IPathMethodHandler
    {
        public string Path => ObjectPath;
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            string? iface = context.Request.InterfaceAsString;
            string? member = context.Request.MemberAsString;

            if (iface == PlayerInterface)
            {
                switch (member)
                {
                    case "Play": owner.PlayRequested?.Invoke(owner, EventArgs.Empty); context.Reply(context.CreateReplyWriter(null).CreateMessage()); return ValueTask.CompletedTask;
                    case "Pause": owner.PauseRequested?.Invoke(owner, EventArgs.Empty); context.Reply(context.CreateReplyWriter(null).CreateMessage()); return ValueTask.CompletedTask;
                    case "PlayPause": owner.PlayPauseRequested?.Invoke(owner, EventArgs.Empty); context.Reply(context.CreateReplyWriter(null).CreateMessage()); return ValueTask.CompletedTask;
                    case "Next": owner.NextRequested?.Invoke(owner, EventArgs.Empty); context.Reply(context.CreateReplyWriter(null).CreateMessage()); return ValueTask.CompletedTask;
                    case "Previous": owner.PreviousRequested?.Invoke(owner, EventArgs.Empty); context.Reply(context.CreateReplyWriter(null).CreateMessage()); return ValueTask.CompletedTask;
                    case "Stop": owner.StopRequested?.Invoke(owner, EventArgs.Empty); context.Reply(context.CreateReplyWriter(null).CreateMessage()); return ValueTask.CompletedTask;
                    case "Seek":
                        long offsetUs = context.Request.GetBodyReader().ReadInt64();
                        owner.SeekRequested?.Invoke(owner, TimeSpan.FromMilliseconds(Math.Max(0, (owner._positionUs + offsetUs) / 1000.0)));
                        context.Reply(context.CreateReplyWriter(null).CreateMessage());
                        return ValueTask.CompletedTask;
                    case "SetPosition":
                        var reader = context.Request.GetBodyReader();
                        _ = reader.ReadObjectPath();
                        long posUs = reader.ReadInt64();
                        owner.SeekRequested?.Invoke(owner, TimeSpan.FromMilliseconds(Math.Max(0, posUs / 1000.0)));
                        context.Reply(context.CreateReplyWriter(null).CreateMessage());
                        return ValueTask.CompletedTask;
                }
            }
            else if (iface == RootInterface && member is "Raise" or "Quit")
            {
                context.Reply(context.CreateReplyWriter(null).CreateMessage());
                return ValueTask.CompletedTask;
            }
            else if (iface == PropertiesInterface && member == "GetAll")
            {
                string reqIface = context.Request.GetBodyReader().ReadString();
                MessageWriter writer = context.CreateReplyWriter("a{sv}");
                var props = reqIface == RootInterface
                    ? new Dictionary<string, VariantValue>
                    {
                        ["Identity"] = VariantValue.String("Screenbox"),
                        ["DesktopEntry"] = VariantValue.String("screenbox"),
                        ["CanQuit"] = VariantValue.Bool(true),
                        ["CanRaise"] = VariantValue.Bool(true),
                        ["HasTrackList"] = VariantValue.Bool(false)
                    }
                    : new Dictionary<string, VariantValue>
                    {
                        ["PlaybackStatus"] = VariantValue.String(owner._playbackStatus),
                        ["LoopStatus"] = VariantValue.String(owner._loopStatus),
                        ["Shuffle"] = VariantValue.Bool(owner._shuffle),
                        ["Volume"] = VariantValue.Double(owner._volume),
                        ["Position"] = VariantValue.Int64(owner._positionUs),
                        ["Metadata"] = owner.BuildMetadataVariant(),
                        ["CanGoNext"] = VariantValue.Bool(true),
                        ["CanGoPrevious"] = VariantValue.Bool(true),
                        ["CanPlay"] = VariantValue.Bool(true),
                        ["CanPause"] = VariantValue.Bool(true),
                        ["CanSeek"] = VariantValue.Bool(true),
                        ["CanControl"] = VariantValue.Bool(true)
                    };
                writer.WriteDictionary(props);
                context.Reply(writer.CreateMessage());
                return ValueTask.CompletedTask;
            }
            else if (iface == PropertiesInterface && member == "Get")
            {
                var reader = context.Request.GetBodyReader();
                string reqIface = reader.ReadString();
                string prop = reader.ReadString();
                MessageWriter writer = context.CreateReplyWriter("v");
                if (reqIface == RootInterface && prop == "Identity")
                    writer.WriteVariantString("Screenbox");
                else if (reqIface == PlayerInterface && prop == "PlaybackStatus")
                    writer.WriteVariantString(owner._playbackStatus);
                else if (reqIface == PlayerInterface && prop == "Volume")
                    writer.WriteVariantDouble(owner._volume);
                else if (reqIface == PlayerInterface && prop == "Position")
                    writer.WriteVariantInt64(owner._positionUs);
                else
                    writer.WriteVariantString(string.Empty);
                context.Reply(writer.CreateMessage());
                return ValueTask.CompletedTask;
            }

            context.ReplyUnknownMethodError();
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class NoOpSystemMediaTransportControlsService : ISystemMediaTransportControlsService
{
    public event EventHandler? PlayRequested { add { } remove { } }
    public event EventHandler? PauseRequested { add { } remove { } }
    public event EventHandler? PlayPauseRequested { add { } remove { } }
    public event EventHandler? NextRequested { add { } remove { } }
    public event EventHandler? PreviousRequested { add { } remove { } }
    public event EventHandler? StopRequested { add { } remove { } }
    public event EventHandler<TimeSpan>? SeekRequested { add { } remove { } }

    public Task InitializeAsync() => Task.CompletedTask;
    public Task UpdateDisplayAsync(string? title, string? artist, string? album, TimeSpan duration, string? artPath) => Task.CompletedTask;
    public void UpdatePlaybackPosition(TimeSpan position, TimeSpan duration) { }
    public void UpdatePlaybackStatus(MediaPlaybackState state) { }
    public void UpdateVolume(double volume) { }
    public void UpdateShuffleAndRepeat(bool shuffle, MediaPlaybackAutoRepeatMode repeatMode) { }
    public void Dispose() { }
}
