using System;
using Microsoft.Extensions.DependencyInjection;
using Screenbox.Core.Services;

namespace Screenbox.Platform;

public static class PlatformServiceExtensions
{
    public static IServiceCollection AddScreenboxPlatform(this IServiceCollection services)
    {
        services.AddSingleton<IAppPathsService, AppPathsService>();
        services.AddSingleton<IFilesService, FilesService>();
        services.AddSingleton<IDisplayRequestService, PlatformDisplayRequestService>();
        services.AddSingleton<ISingleInstanceService, SingleInstanceIpcService>();

        if (OperatingSystem.IsLinux())
        {
            services.AddSingleton<ISystemMediaTransportControlsService, LinuxMprisService>();
        }
        else
        {
            services.AddSingleton<ISystemMediaTransportControlsService, NoOpSystemMediaTransportControlsService>();
        }

        return services;
    }
}
