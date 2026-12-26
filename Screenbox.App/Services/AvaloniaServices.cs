using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.Services;

namespace Screenbox.App.Services;

public sealed class AvaloniaDispatcherService : IDispatcherService
{
    public bool HasThreadAccess => Dispatcher.UIThread.CheckAccess();

    public bool TryEnqueue(Action action)
    {
        Dispatcher.UIThread.Post(action);
        return true;
    }

    public void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}

public sealed class AvaloniaWindowService : IWindowService
{
    private Window? _window;
    private WindowState _previousState = WindowState.Normal;
    private Size _previousSize = new(1280, 760);
    private bool _previousTopmost;

    public WindowViewMode ViewMode { get; private set; } = WindowViewMode.Default;

    public void Attach(Window window) => _window = window;

    public bool TryEnterFullScreen()
    {
        if (_window is null || ViewMode == WindowViewMode.FullScreen) return false;
        if (ViewMode == WindowViewMode.Default)
        {
            _previousState = _window.WindowState;
            _previousSize = new Size(_window.Width, _window.Height);
            _previousTopmost = _window.Topmost;
        }
        _window.Topmost = false;
        _window.WindowState = WindowState.FullScreen;
        ViewMode = WindowViewMode.FullScreen;
        return true;
    }

    public void ExitFullScreen()
    {
        if (_window is null || ViewMode != WindowViewMode.FullScreen) return;
        _window.WindowState = _previousState == WindowState.FullScreen ? WindowState.Normal : _previousState;
        _window.Topmost = _previousTopmost;
        ViewMode = WindowViewMode.Default;
        ShowCursor();
    }

    public void ToggleFullScreen()
    {
        if (ViewMode == WindowViewMode.FullScreen) ExitFullScreen();
        else TryEnterFullScreen();
    }

    public void EnterCompactOverlay()
    {
        if (_window is null || ViewMode == WindowViewMode.Compact) return;
        if (ViewMode == WindowViewMode.FullScreen) ExitFullScreen();
        _previousState = _window.WindowState;
        _previousSize = new Size(_window.Width, _window.Height);
        _previousTopmost = _window.Topmost;

        _window.WindowState = WindowState.Normal;
        _window.Width = 480;
        _window.Height = 270;
        _window.Topmost = true;
        ViewMode = WindowViewMode.Compact;
    }

    public void ExitCompactOverlay()
    {
        if (_window is null || ViewMode != WindowViewMode.Compact) return;
        _window.Topmost = _previousTopmost;
        _window.Width = Math.Max(900, _previousSize.Width);
        _window.Height = Math.Max(600, _previousSize.Height);
        _window.WindowState = _previousState;
        ViewMode = WindowViewMode.Default;
    }

    public void ToggleCompactOverlay()
    {
        if (ViewMode == WindowViewMode.Compact) ExitCompactOverlay();
        else EnterCompactOverlay();
    }

    public void ResizeVideoWindow(int width, int height, double scale = 1.0)
    {
        if (_window is null || width <= 0 || height <= 0) return;
        if (ViewMode == WindowViewMode.FullScreen) ExitFullScreen();
        _window.WindowState = WindowState.Normal;

        var screen = _window.Screens.ScreenFromWindow(_window) ?? _window.Screens.Primary;
        double maxW = screen?.WorkingArea.Width / (screen?.Scaling ?? 1.0) ?? 1920;
        double maxH = screen?.WorkingArea.Height / (screen?.Scaling ?? 1.0) ?? 1080;

        double targetW = Math.Clamp(width * scale, 480, maxW * 0.96);
        double targetH = Math.Clamp(height * scale, 320, maxH * 0.96);
        _window.Width = targetW;
        _window.Height = targetH;
    }

    public void HideCursor()
    {
        if (_window is not null)
            _window.Cursor = new Cursor(StandardCursorType.None);
    }

    public void ShowCursor()
    {
        if (_window is not null)
            _window.Cursor = Cursor.Default;
    }

    public void SetTitle(string title)
    {
        if (_window is not null)
            _window.Title = string.IsNullOrWhiteSpace(title) ? "Screenbox" : title;
    }
}

public sealed class AvaloniaFilePickerService : IFilePickerService
{
    private Window? _window;
    public void Attach(Window window) => _window = window;

    public async Task<IReadOnlyList<string>> PickMediaFilesAsync(bool allowMultiple = true)
    {
        if (_window?.StorageProvider is not { } sp) return [];

        var patterns = FilesHelpers.SupportedFormats.Select(e => "*" + e).ToArray();
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open media files",
            AllowMultiple = allowMultiple,
            FileTypeFilter =
            [
                new FilePickerFileType("Media files") { Patterns = patterns },
                FilePickerFileTypes.All
            ]
        });

        return files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).Cast<string>().ToList();
    }

    public async Task<string?> PickSubtitleFileAsync()
    {
        if (_window?.StorageProvider is not { } sp) return null;

        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add subtitle file",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Subtitle files") { Patterns = FilesHelpers.SupportedSubtitleFormats.Select(e => "*" + e).ToArray() },
                FilePickerFileTypes.All
            ]
        });

        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string? title = null)
    {
        if (_window?.StorageProvider is not { } sp) return null;

        var folders = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title ?? "Open folder",
            AllowMultiple = false
        });

        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveFileAsync(string suggestedFileName, string defaultExtension, string filterName)
    {
        if (_window?.StorageProvider is not { } sp) return null;

        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save file",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = defaultExtension.TrimStart('.'),
            FileTypeChoices =
            [
                new FilePickerFileType(filterName) { Patterns = ["*" + defaultExtension] }
            ]
        });

        return file?.TryGetLocalPath();
    }
}

public sealed class NavigationService : INavigationService
{
    private readonly Stack<(NavigationPageKey Page, object? Parameter)> _backStack = new();
    private NavigationPageKey _currentPage = NavigationPageKey.Home;
    private object? _currentParam;

    public event EventHandler<(NavigationPageKey Page, object? Parameter)>? Navigated;
    public bool CanGoBack => _backStack.Count > 0;
    public NavigationPageKey CurrentPage => _currentPage;

    public void Navigate(NavigationPageKey page, object? parameter = null)
    {
        if (_currentPage == page && Equals(_currentParam, parameter))
            return;

        _backStack.Push((_currentPage, _currentParam));
        _currentPage = page;
        _currentParam = parameter;
        Navigated?.Invoke(this, (page, parameter));
    }

    public bool GoBack()
    {
        if (_backStack.Count == 0) return false;
        var prev = _backStack.Pop();
        _currentPage = prev.Page;
        _currentParam = prev.Parameter;
        Navigated?.Invoke(this, prev);
        return true;
    }
}
