using Microsoft.Extensions.DependencyInjection;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Services;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core;

public static class CoreServiceExtensions
{
    public static IServiceCollection AddScreenboxCore(this IServiceCollection services)
    {
        // Contexts
        services.AddSingleton<PlayerContext>();
        services.AddSingleton<WindowContext>();
        services.AddSingleton<CastContext>();
        services.AddSingleton<SettingsContext>();

        // Factories
        services.AddSingleton<IMediaSourceFactory, MediaSourceFactory>();
        services.AddSingleton<MediaViewModelFactory>();

        // Services
        services.AddSingleton<ISettingsStorage, JsonSettingsStorage>();
        services.AddSingleton<IDatabaseService, DatabaseService>();
        services.AddSingleton<ISourceMetadataService, AtlMetadataService>();
        services.AddSingleton<IPlaybackMetadataService, VlcMetadataService>();
        services.AddSingleton<IMediaThumbnailService, MediaThumbnailService>();
        services.AddSingleton<IPlaylistThumbnailService, PlaylistThumbnailService>();
        services.AddSingleton<ISubtitleService, SubtitleService>();
        services.AddSingleton<ILibraryService, LibraryService>();
        services.AddSingleton<IPlaylistService, PlaylistService>();
        services.AddSingleton<IPlaybackProgressTracker, PlaybackProgressTracker>();
        services.AddSingleton<IPlayerService, PlayerService>();
        services.AddSingleton<ICastService, CastService>();
        services.AddSingleton<IResourceService>(_ => new ReswResourceService());

        // Coordinators
        services.AddSingleton<PlayQueueCoordinator>();
        services.AddSingleton<LibraryCoordinator>();

        // ViewModels
        services.AddSingleton<PlayerControlsViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<LibraryPagesViewModel>();
        services.AddSingleton<SettingsViewModel>();

        return services;
    }
}
