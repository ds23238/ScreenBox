using System;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using SkiaSharp;

namespace Screenbox.UI.Helpers;

/// <summary>
/// Produces blurred, softly tinted Avalonia bitmaps from cover art bytes using SkiaSharp
/// for the floating MiniPlayer card and full audio player background (matching Screenbox reference screenshots).
/// </summary>
public static class BlurredCoverHelper
{
    public static Bitmap? CreateBlurredBackground(byte[]? imageBytes, bool darkTheme)
    {
        if (imageBytes is not { Length: > 0 })
            return null;

        try
        {
            using SKBitmap? src = SKBitmap.Decode(imageBytes);
            if (src is null || src.Width <= 0 || src.Height <= 0)
                return null;

            const int w = 240;
            const int h = 120;
            using SKSurface surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
            SKCanvas canvas = surface.Canvas;
            canvas.Clear(darkTheme ? new SKColor(28, 28, 30) : new SKColor(240, 240, 242));

            using (SKImageFilter blur = SKImageFilter.CreateBlur(18f, 18f))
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

                canvas.DrawBitmap(src, srcRect, new SKRect(-24, -24, w + 24, h + 24), paint);
            }

            // Apply subtle theme-aware scrim so foreground controls always maintain crisp contrast
            byte overlayAlpha = darkTheme ? (byte)155 : (byte)185;
            SKColor overlay = darkTheme
                ? new SKColor(20, 20, 24, overlayAlpha)
                : new SKColor(246, 246, 248, overlayAlpha);
            using (SKPaint scrim = new() { Color = overlay })
            {
                canvas.DrawRect(0, 0, w, h, scrim);
            }

            using SKImage snapshot = surface.Snapshot();
            using SKData encoded = snapshot.Encode(SKEncodedImageFormat.Png, 90);
            using MemoryStream ms = new(encoded.ToArray());
            return new Bitmap(ms);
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
