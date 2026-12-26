using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using SkiaSharp;

namespace Screenbox.UI.Helpers;

/// <summary>
/// Weak-referenced bitmap cache keyed by source byte[] reference so switching views or cards
/// never synchronously re-decodes large cover art bitmaps while still letting GC reclaim unused covers.
/// </summary>
public static class BitmapCache
{
    private static readonly ConditionalWeakTable<byte[], ConcurrentDictionary<int, Bitmap>> Cache = new();

    public static bool TryGetCachedThumbnail(byte[]? imageBytes, int decodeWidth, out Bitmap? bitmap)
    {
        bitmap = null;
        if (imageBytes is not { Length: > 0 })
            return false;

        if (Cache.TryGetValue(imageBytes, out var byWidth) && byWidth.TryGetValue(decodeWidth, out var existing))
        {
            bitmap = existing;
            return true;
        }

        return false;
    }

    public static Bitmap? GetOrDecodeThumbnail(byte[]? imageBytes, int decodeWidth = 240)
    {
        if (imageBytes is not { Length: > 0 })
            return null;

        var byWidth = Cache.GetOrCreateValue(imageBytes);
        if (byWidth.TryGetValue(decodeWidth, out var existing))
            return existing;

        try
        {
            using MemoryStream ms = new(imageBytes);
            Bitmap decoded = Bitmap.DecodeToWidth(ms, decodeWidth);
            return byWidth.GetOrAdd(decodeWidth, decoded);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Produces blurred, softly tinted Avalonia bitmaps from cover art bytes using SkiaSharp
/// for the floating MiniPlayer card and full audio player background (matching Screenbox reference screenshots).
/// </summary>
public static class BlurredCoverHelper
{
    private static readonly ConditionalWeakTable<byte[], ConcurrentDictionary<(bool DarkTheme, bool FullWindow), Bitmap>> BlurCache = new();

    public static bool TryGetCachedBlurredBackground(byte[]? imageBytes, bool darkTheme, bool fullWindow, out Bitmap? bitmap)
    {
        bitmap = null;
        if (imageBytes is not { Length: > 0 })
            return false;

        if (BlurCache.TryGetValue(imageBytes, out var variants) &&
            variants.TryGetValue((darkTheme, fullWindow), out var existing))
        {
            bitmap = existing;
            return true;
        }

        return false;
    }

    public static Bitmap? CreateBlurredBackground(byte[]? imageBytes, bool darkTheme, bool fullWindow = false)
    {
        if (imageBytes is not { Length: > 0 })
            return null;

        var variants = BlurCache.GetOrCreateValue(imageBytes);
        if (variants.TryGetValue((darkTheme, fullWindow), out var existing))
            return existing;

        try
        {
            using SKBitmap? src = SKBitmap.Decode(imageBytes);
            if (src is null || src.Width <= 0 || src.Height <= 0)
                return null;

            int w = fullWindow ? 320 : 240;
            int h = fullWindow ? 200 : 120;
            float sigma = fullWindow ? 26f : 18f;
            float pad = fullWindow ? 40f : 24f;

            using SKSurface surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
            SKCanvas canvas = surface.Canvas;
            canvas.Clear(darkTheme ? new SKColor(28, 28, 30) : new SKColor(240, 240, 242));

            using (SKImageFilter blur = SKImageFilter.CreateBlur(sigma, sigma))
            using (SKPaint paint = new() { IsAntialias = true, ImageFilter = blur })
            {
                float srcAspect = (float)src.Width / src.Height;
                float dstAspect = (float)w / h;
                SKRect srcRect;
                if (srcAspect > dstAspect)
                {
                    float cropW = src.Height * dstAspect;
                    srcRect = new SKRect((src.Width - cropW) / 2f, 0, (src.Width + cropW) / 2f, src.Height);
                }
                else
                {
                    float cropH = src.Width / dstAspect;
                    srcRect = new SKRect(0, (src.Height - cropH) / 2f, src.Width, (src.Height + cropH) / 2f);
                }

                canvas.DrawBitmap(src, srcRect, new SKRect(-pad, -pad, w + pad, h + pad), paint);
            }

            // Apply frosted theme-aware tint matching upstream Screenbox AcrylicBrush
            SKColor overlay = fullWindow
                ? (darkTheme ? new SKColor(28, 28, 32, 138) : new SKColor(248, 248, 250, 125))
                : (darkTheme ? new SKColor(20, 20, 24, 155) : new SKColor(246, 246, 248, 185));
            using (SKPaint scrim = new() { Color = overlay })
            {
                canvas.DrawRect(0, 0, w, h, scrim);
            }

            using SKImage snapshot = surface.Snapshot();
            using SKData encoded = snapshot.Encode(SKEncodedImageFormat.Png, 90);
            using MemoryStream ms = new(encoded.ToArray());
            Bitmap result = new(ms);
            return variants.GetOrAdd((darkTheme, fullWindow), result);
        }
        catch
        {
            return null;
        }
    }
}

public sealed class BytesToBitmapConverter : IValueConverter
{
    public static readonly BytesToBitmapConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is byte[] { Length: > 0 } bytes)
        {
            try
            {
                using MemoryStream ms = new(bytes);
                return new Bitmap(ms);
            }
            catch
            {
                return null;
            }
        }

        if (value is string path && File.Exists(path))
        {
            try { return new Bitmap(path); } catch { return null; }
        }

        return null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class DurationConverter : IValueConverter
{
    public static readonly DurationConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is TimeSpan ts ? FilesHelpers.FormatDuration(ts) : "0:00";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class NotNullOrEmptyConverter : IValueConverter
{
    public static readonly NotNullOrEmptyConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null => false,
        string s => !string.IsNullOrWhiteSpace(s),
        byte[] b => b.Length > 0,
        _ => true
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class PlayPauseGlyphConverter : IValueConverter
{
    public static readonly PlayPauseGlyphConverter Instance = new();

    // Verified codepoints in ScreenboxFluentIcons.ttf: U+E768 (Play), U+E769 (Pause)
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? "\uE769" : "\uE768";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class RepeatGlyphConverter : IValueConverter
{
    public static readonly RepeatGlyphConverter Instance = new();

    // Verified codepoints in ScreenboxFluentIcons.ttf: U+E8EE (RepeatAll), U+E8ED (RepeatOne), U+F5E7 (RepeatOff)
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is MediaPlaybackAutoRepeatMode mode
            ? mode switch
            {
                MediaPlaybackAutoRepeatMode.List => "\uE8EE",
                MediaPlaybackAutoRepeatMode.Track => "\uE8ED",
                _ => "\uF5E7"
            }
            : "\uF5E7";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ShuffleGlyphConverter : IValueConverter
{
    public static readonly ShuffleGlyphConverter Instance = new();

    // Verified codepoints in ScreenboxFluentIcons.ttf: U+E8B1 (Shuffle), U+F002A (ShuffleOff)
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? "\uE8B1" : "\U000F002A";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MediaTypeGlyphConverter : IValueConverter
{
    public static readonly MediaTypeGlyphConverter Instance = new();

    // Verified codepoints in ScreenboxFluentIcons.ttf: U+E8B2 (Movies), U+E8D6 (Audio), U+F00A8 (Playlist)
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is MediaPlaybackType type
            ? type switch
            {
                MediaPlaybackType.Music => "\uE8D6",
                MediaPlaybackType.Playlist => "\U000F00A8",
                _ => "\uE8B2"
            }
            : "\uE8B2";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
