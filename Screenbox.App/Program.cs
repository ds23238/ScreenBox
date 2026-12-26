using System;
using System.IO;
using System.Linq;
using Avalonia;
using Screenbox.App.Services;
using Screenbox.Core.Services;
using Screenbox.Platform;

namespace Screenbox.App;

internal static class Program
{
    public static string? ScreenshotVerifyDir { get; private set; }
    public static string[] StartupMediaArgs { get; private set; } = [];

    [STAThread]
    public static void Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--screenshot-verify" && i + 1 < args.Length)
            {
                ScreenshotVerifyDir = args[i + 1];
                i++;
            }
            else if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                StartupMediaArgs = [.. StartupMediaArgs, args[i]];
            }
        }

        // Try forwarding args to an already-running instance unless in screenshot verification mode
        if (ScreenshotVerifyDir is null && StartupMediaArgs.Length > 0)
        {
            try
            {
                var paths = new AppPathsService();
                using var ipc = new SingleInstanceIpcService(paths);
                if (ipc.TryForwardArgumentsAsync(StartupMediaArgs).GetAwaiter().GetResult())
                    return;
            }
            catch
            {
            }
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
