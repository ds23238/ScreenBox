using System;
using System.Collections.Generic;
using Screenbox.Core.Enums;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;

namespace Screenbox.Core.Messages;

public sealed record PlayMediaMessage(IMediaSource Source, bool StartImmediately = true, string? DisplayName = null);
public sealed record PlayFilesMessage(IReadOnlyList<string> Paths, int StartIndex = 0, bool EnqueueNeighbors = true);
public sealed record QueueFilesMessage(IReadOnlyList<string> Paths, bool PlayNext = false);
public sealed record OpenUrlMessage(Uri Uri, string? DisplayName = null);
public sealed record NotificationMessage(string Title, string? Message = null, NotificationLevel Level = NotificationLevel.Information);
public sealed record TogglePlayerVisibilityMessage(PlayerVisibilityState State);
public sealed record DragDropMessage(IReadOnlyList<string> Paths, IReadOnlyList<Uri> Uris);
public sealed record ChangeAspectRatioMessage(AspectRatioMode Mode);
public sealed record ChangeVideoTransformMessage(VideoTransform Transform);
public sealed record NavigateToPageMessage(NavigationPageKey Page, object? Parameter = null);
public sealed record LibraryUpdatedMessage(MediaPlaybackType MediaType);
public sealed record RecentUpdatedMessage;
public sealed record PlaylistsUpdatedMessage;
public sealed record ThemeChangedMessage(ThemeOption Theme);
public sealed record LanguageChangedMessage(string LanguageTag);
public sealed record RequestLoginDialogMessage(string Title, string Text, string DefaultUsername, Action<string?, string?, bool> Callback);
public sealed record UpdateMediaOptionsMessage(string Location, string[] Options);
public sealed record OpenFileLocationMessage(string Path);
public sealed record ShowPropertiesMessage(MediaInfo? Info, string Location);
