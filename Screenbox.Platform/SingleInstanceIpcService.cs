using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.Services;

namespace Screenbox.Platform;

/// <summary>
/// Single-instance IPC replacing Windows.ApplicationModel.AppInstance:
/// - Linux: Unix domain socket
/// - Windows: Named pipe
/// </summary>
public sealed class SingleInstanceIpcService : ISingleInstanceService
{
    private readonly IAppPathsService _paths;
    private readonly CancellationTokenSource _cts = new();
    private Socket? _unixListener;
    private Task? _serverTask;

    public event EventHandler<IReadOnlyList<string>>? ArgumentsReceived;

    public SingleInstanceIpcService(IAppPathsService paths)
    {
        _paths = paths;
    }

    public async Task<bool> TryForwardArgumentsAsync(IReadOnlyList<string> args)
    {
        string payload = JsonSerializer.Serialize(args);
        byte[] bytes = Encoding.UTF8.GetBytes(payload);

        try
        {
            if (OperatingSystem.IsLinux())
            {
                if (!File.Exists(_paths.IpcEndpointPath)) return false;
                using Socket client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await client.ConnectAsync(new UnixDomainSocketEndPoint(_paths.IpcEndpointPath));
                await client.SendAsync(bytes, SocketFlags.None);
                return true;
            }
            else if (OperatingSystem.IsWindows())
            {
                using NamedPipeClientStream pipe = new(".", _paths.IpcEndpointPath, PipeDirection.Out);
                await pipe.ConnectAsync(250);
                await pipe.WriteAsync(bytes);
                return true;
            }
        }
        catch
        {
            // Stale socket or no running instance
        }

        return false;
    }

    public void StartServer()
    {
        if (_serverTask is not null) return;
        _serverTask = OperatingSystem.IsLinux()
            ? Task.Run(() => RunUnixServerAsync(_cts.Token))
            : Task.Run(() => RunPipeServerAsync(_cts.Token));
    }

    private async Task RunUnixServerAsync(CancellationToken ct)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_paths.IpcEndpointPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(_paths.IpcEndpointPath)) File.Delete(_paths.IpcEndpointPath);

            _unixListener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _unixListener.Bind(new UnixDomainSocketEndPoint(_paths.IpcEndpointPath));
            _unixListener.Listen(8);

            while (!ct.IsCancellationRequested)
            {
                using Socket client = await _unixListener.AcceptAsync(ct);
                using MemoryStream ms = new();
                byte[] buffer = new byte[4096];
                int read;
                while ((read = await client.ReceiveAsync(buffer, SocketFlags.None, ct)) > 0)
                {
                    ms.Write(buffer, 0, read);
                }
                DispatchPayload(ms.ToArray());
            }
        }
        catch
        {
        }
    }

    private async Task RunPipeServerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using NamedPipeServerStream pipe = new(_paths.IpcEndpointPath, PipeDirection.In, 4);
                await pipe.WaitForConnectionAsync(ct);
                using MemoryStream ms = new();
                await pipe.CopyToAsync(ms, ct);
                DispatchPayload(ms.ToArray());
            }
            catch
            {
            }
        }
    }

    private void DispatchPayload(byte[] bytes)
    {
        if (bytes.Length == 0) return;
        try
        {
            var args = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(bytes));
            if (args is not null) ArgumentsReceived?.Invoke(this, args);
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _unixListener?.Dispose(); } catch { }
        if (OperatingSystem.IsLinux())
        {
            try { if (File.Exists(_paths.IpcEndpointPath)) File.Delete(_paths.IpcEndpointPath); } catch { }
        }
        _cts.Dispose();
    }
}
