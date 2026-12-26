using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Services;
using Tmds.DBus.Protocol;

namespace Screenbox.Platform;

/// <summary>
/// Prevents display sleep / screensaver during video playback:
/// - Linux: org.freedesktop.ScreenSaver D-Bus interface (graceful no-op if D-Bus unavailable)
/// - Windows: kernel32 SetThreadExecutionState
/// </summary>
public sealed class PlatformDisplayRequestService : IDisplayRequestService
{
    private readonly ILogger<PlatformDisplayRequestService> _logger;
    private DBusConnection? _connection;
    private uint _cookie;
    private bool _active;

    public PlatformDisplayRequestService(ILogger<PlatformDisplayRequestService> logger)
    {
        _logger = logger;
    }

    public void RequestActive()
    {
        if (_active) return;
        _active = true;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                NativeMethods.SetThreadExecutionState(
                    NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED);
            }
            catch
            {
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            _ = InhibitLinuxAsync();
        }
    }

    public void RequestRelease()
    {
        if (!_active) return;
        _active = false;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
            }
            catch
            {
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            _ = UninhibitLinuxAsync();
        }
    }

    private async Task InhibitLinuxAsync()
    {
        try
        {
            string? addr = DBusAddress.Session;
            if (string.IsNullOrEmpty(addr)) return;

            _connection ??= new DBusConnection(addr);
            await _connection.ConnectAsync();

            MessageBuffer msg = CreateInhibitMessage(_connection);
            _cookie = await _connection.CallMethodAsync(msg, static (Message m, object? _) =>
            {
                Reader reader = m.GetBodyReader();
                return reader.ReadUInt32();
            });
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "ScreenSaver D-Bus inhibit unavailable.");
        }
    }

    private async Task UninhibitLinuxAsync()
    {
        if (_connection is null || _cookie == 0) return;
        try
        {
            MessageBuffer msg = CreateUninhibitMessage(_connection, _cookie);
            await _connection.CallMethodAsync(msg);
            _cookie = 0;
        }
        catch
        {
        }
    }

    private static MessageBuffer CreateInhibitMessage(DBusConnection connection)
    {
        MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: "org.freedesktop.ScreenSaver",
            path: "/org/freedesktop/ScreenSaver",
            @interface: "org.freedesktop.ScreenSaver",
            signature: "ss",
            member: "Inhibit");
        writer.WriteString("Screenbox");
        writer.WriteString("Video playback active");
        return writer.CreateMessage();
    }

    private static MessageBuffer CreateUninhibitMessage(DBusConnection connection, uint cookie)
    {
        MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: "org.freedesktop.ScreenSaver",
            path: "/org/freedesktop/ScreenSaver",
            @interface: "org.freedesktop.ScreenSaver",
            signature: "u",
            member: "UnInhibit");
        writer.WriteUInt32(cookie);
        return writer.CreateMessage();
    }

    public void Dispose()
    {
        RequestRelease();
        _connection?.Dispose();
        _connection = null;
    }

    private static class NativeMethods
    {
        public const uint ES_CONTINUOUS = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;

        [DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint esFlags);
    }
}
