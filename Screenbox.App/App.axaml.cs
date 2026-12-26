using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Screenbox.App.Localization;
using Screenbox.App.Services;
using Screenbox.Core;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Services;
using Screenbox.Platform;

namespace Screenbox.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            b.SetMinimumLevel(LogLevel.Information);
            b.AddConsole();
        });
        services.AddSingleton<IDispatcherService, AvaloniaDispatcherService>();
        services.AddSingleton<AvaloniaWindowService>();
        services.AddSingleton<IWindowService>(sp => sp.GetRequiredService<AvaloniaWindowService>());
        services.AddSingleton<AvaloniaFilePickerService>();
        services.AddSingleton<IFilePickerService>(sp => sp.GetRequiredService<AvaloniaFilePickerService>());
        services.AddSingleton<INavigationService, NavigationService>();

        services.AddScreenboxPlatform();
        services.AddScreenboxCore();

        Services = services.BuildServiceProvider();

        var settings = Services.GetRequiredService<SettingsContext>();
        ApplyTheme(settings.Theme);

        var resources = Services.GetRequiredService<IResourceService>();
        if (!string.IsNullOrEmpty(settings.AppLanguage))
            resources.SetLanguage(settings.AppLanguage);
        Localizer.Attach(resources);

        WeakReferenceMessenger.Default.Register<ThemeChangedMessage>(this, (_, m) => ApplyTheme(m.Theme));

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow();
            desktop.MainWindow = mainWindow;

            desktop.ShutdownRequested += (_, _) =>
            {
                try
                {
                    Services.GetService<ISingleInstanceService>()?.Dispose();
                    Services.GetService<PlayQueueCoordinator>()?.Dispose();
                    Services.GetService<ISystemMediaTransportControlsService>()?.Dispose();
                    Services.GetService<IDisplayRequestService>()?.Dispose();
                }
                catch
                {
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void ApplyTheme(ThemeOption theme)
    {
        RequestedThemeVariant = theme switch
        {
            ThemeOption.Light => ThemeVariant.Light,
            ThemeOption.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }
}
