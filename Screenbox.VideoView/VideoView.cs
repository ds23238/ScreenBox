using System;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using Screenbox.Core.Enums;

namespace Screenbox.VideoView;

/// <summary>
/// Cross-platform Avalonia 12 video surface for LibVLCSharp 3.10.2 using a triple-buffered
/// RV32 native memory ring swapped into a WriteableBitmap. Eliminates airspace issues on
/// X11, Wayland, Xvfb, and Windows so Fluent overlays, menus, and subtitles composite cleanly.
/// </summary>
public sealed class VideoView : Control, IDisposable
{
    public static readonly StyledProperty<MediaPlayer?> MediaPlayerProperty =
        AvaloniaProperty.Register<VideoView, MediaPlayer?>(nameof(MediaPlayer));

    public static readonly StyledProperty<AspectRatioMode> AspectRatioModeProperty =
        AvaloniaProperty.Register<VideoView, AspectRatioMode>(nameof(AspectRatioMode), AspectRatioMode.Auto);

    public static readonly StyledProperty<VideoTransform> VideoTransformProperty =
        AvaloniaProperty.Register<VideoView, VideoTransform>(nameof(VideoTransform), VideoTransform.None);

    private readonly object _bufferLock = new();
    private readonly IntPtr[] _buffers = new IntPtr[3];
    private int _writeIndex = 0;
    private int _readyIndex = 1;
    private int _displayIndex = 2;
    private bool _hasNewFrame;

    private uint _videoWidth;
    private uint _videoHeight;
    private uint _pitch;
    private int _bufferByteSize;
    private long _renderedFrameCount;
    private int _invalidatePending;

    private WriteableBitmap? _bitmap;
    private MediaPlayer? _attachedPlayer;
    private MediaPlayer.LibVLCVideoFormatCb? _formatCb;
    private MediaPlayer.LibVLCVideoCleanupCb? _cleanupCb;
    private MediaPlayer.LibVLCVideoLockCb? _lockCb;
    private MediaPlayer.LibVLCVideoUnlockCb? _unlockCb;
    private MediaPlayer.LibVLCVideoDisplayCb? _displayCb;
    private bool _disposed;

    static VideoView()
    {
        AffectsRender<VideoView>(AspectRatioModeProperty, VideoTransformProperty);
    }

    public VideoView()
    {
        ClipToBounds = true;
    }

    public MediaPlayer? MediaPlayer
    {
        get => GetValue(MediaPlayerProperty);
        set => SetValue(MediaPlayerProperty, value);
    }

    public AspectRatioMode AspectRatioMode
    {
        get => GetValue(AspectRatioModeProperty);
        set => SetValue(AspectRatioModeProperty, value);
    }

    public VideoTransform VideoTransform
    {
        get => GetValue(VideoTransformProperty);
        set => SetValue(VideoTransformProperty, value);
    }

    public long RenderedFrameCount => Interlocked.Read(ref _renderedFrameCount);
    public uint VideoWidth => _videoWidth;
    public uint VideoHeight => _videoHeight;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MediaPlayerProperty)
        {
            DetachPlayer();
            AttachPlayer(change.GetNewValue<MediaPlayer?>());
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_attachedPlayer is null && MediaPlayer is not null)
        {
            AttachPlayer(MediaPlayer);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // Keep callback lifetime safe while detached
    }

    private void AttachPlayer(MediaPlayer? player)
    {
        if (player is null || _disposed) return;
        _attachedPlayer = player;

        // Keep strong references to delegates so GC never collects native callbacks
        _formatCb = VideoFormatCallback;
        _cleanupCb = VideoCleanupCallback;
        _lockCb = VideoLockCallback;
        _unlockCb = VideoUnlockCallback;
        _displayCb = VideoDisplayCallback;

        player.SetVideoFormatCallbacks(_formatCb, _cleanupCb);
        player.SetVideoCallbacks(_lockCb, _unlockCb, _displayCb);
    }

    private void DetachPlayer()
    {
        if (_attachedPlayer is null) return;
        try
        {
            _attachedPlayer.SetVideoCallbacks(null!, null!, null!);
            _attachedPlayer.SetVideoFormatCallbacks(null!, null!);
        }
        catch
        {
        }
        _attachedPlayer = null;
        FreeBuffers();
    }

    private uint VideoFormatCallback(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        // Standard LibVLC 32-bit RGB chroma (B, G, R, X/A on little-endian -> matches Avalonia Bgra8888)
        byte[] rv32 = [(byte)'R', (byte)'V', (byte)'3', (byte)'2'];
        Marshal.Copy(rv32, 0, chroma, 4);

        uint w = Math.Max(1, Math.Min(width, 8192));
        uint h = Math.Max(1, Math.Min(height, 8192));
        uint pitch = (w * 4 + 31) & ~31u;

        width = w;
        height = h;
        pitches = pitch;
        lines = h;

        lock (_bufferLock)
        {
            _videoWidth = w;
            _videoHeight = h;
            _pitch = pitch;
            int required = checked((int)(pitch * h));
            if (required != _bufferByteSize || _buffers[0] == IntPtr.Zero)
            {
                FreeBuffersLocked();
                _bufferByteSize = required;
                for (int i = 0; i < _buffers.Length; i++)
                {
                    _buffers[i] = Marshal.AllocHGlobal(required);
                }
                _writeIndex = 0;
                _readyIndex = 1;
                _displayIndex = 2;
                _hasNewFrame = false;
            }
        }

        return 1;
    }

    private void VideoCleanupCallback(ref IntPtr opaque)
    {
        // Keep last frame visible on stop until disposed or next item
    }

    private IntPtr VideoLockCallback(IntPtr opaque, IntPtr planes)
    {
        lock (_bufferLock)
        {
            IntPtr ptr = _buffers[_writeIndex];
            Marshal.WriteIntPtr(planes, ptr);
            return ptr;
        }
    }

    private void VideoUnlockCallback(IntPtr opaque, IntPtr picture, IntPtr planes)
    {
    }

    private void VideoDisplayCallback(IntPtr opaque, IntPtr picture)
    {
        lock (_bufferLock)
        {
            (_writeIndex, _readyIndex) = (_readyIndex, _writeIndex);
            _hasNewFrame = true;
        }

        Interlocked.Increment(ref _renderedFrameCount);

        if (Interlocked.Exchange(ref _invalidatePending, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _invalidatePending, 0);
                if (!_disposed)
                    InvalidateVisual();
            }, DispatcherPriority.Render);
        }
    }

    public override unsafe void Render(DrawingContext context)
    {
        base.Render(context);
        Rect bounds = new(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);

        uint w, h, pitch;
        IntPtr srcPtr = IntPtr.Zero;
        bool copyFrame = false;

        lock (_bufferLock)
        {
            w = _videoWidth;
            h = _videoHeight;
            pitch = _pitch;
            if (_hasNewFrame && w > 0 && h > 0 && _buffers[_readyIndex] != IntPtr.Zero)
            {
                (_readyIndex, _displayIndex) = (_displayIndex, _readyIndex);
                srcPtr = _buffers[_displayIndex];
                _hasNewFrame = false;
                copyFrame = true;
            }
        }

        if (w == 0 || h == 0)
            return;

        if (_bitmap is null || _bitmap.PixelSize.Width != (int)w || _bitmap.PixelSize.Height != (int)h)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(
                new PixelSize((int)w, (int)h),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);
        }

        if (copyFrame && srcPtr != IntPtr.Zero)
        {
            using ILockedFramebuffer fb = _bitmap.Lock();
            int rowBytes = Math.Min((int)pitch, fb.RowBytes);
            int srcStride = (int)pitch;
            byte* src = (byte*)srcPtr;
            byte* dst = (byte*)fb.Address;
            for (int y = 0; y < h; y++)
            {
                Buffer.MemoryCopy(src + (long)y * srcStride, dst + (long)y * fb.RowBytes, fb.RowBytes, rowBytes);
            }
        }

        Rect dest = CalculateDestRect(bounds, w, h, AspectRatioMode, VideoTransform);
        Rect srcRect = new(0, 0, w, h);

        using (PushTransformState(context, bounds, VideoTransform))
        {
            context.DrawImage(_bitmap, srcRect, dest);
        }
    }

    private static IDisposable PushTransformState(DrawingContext context, Rect bounds, VideoTransform transform)
    {
        if (transform == VideoTransform.None)
            return NoOpDisposable.Instance;

        double cx = bounds.Width / 2.0;
        double cy = bounds.Height / 2.0;
        Matrix m = transform switch
        {
            VideoTransform.Rotate90 => Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(Math.PI / 2.0) * Matrix.CreateTranslation(cx, cy),
            VideoTransform.Rotate180 => Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(Math.PI) * Matrix.CreateTranslation(cx, cy),
            VideoTransform.Rotate270 => Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(-Math.PI / 2.0) * Matrix.CreateTranslation(cx, cy),
            VideoTransform.FlipHorizontal => Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(cx, cy),
            VideoTransform.FlipVertical => Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateScale(1, -1) * Matrix.CreateTranslation(cx, cy),
            _ => Matrix.Identity
        };
        return context.PushTransform(m);
    }

    private static Rect CalculateDestRect(Rect bounds, uint videoW, uint videoH, AspectRatioMode mode, VideoTransform transform)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || videoW == 0 || videoH == 0)
            return bounds;

        if (mode == AspectRatioMode.Fill)
            return bounds;

        double targetAspect = mode switch
        {
            AspectRatioMode.Ratio16x9 => 16.0 / 9.0,
            AspectRatioMode.Ratio4x3 => 4.0 / 3.0,
            AspectRatioMode.Ratio21x9 => 21.0 / 9.0,
            AspectRatioMode.Ratio1x1 => 1.0,
            _ => (double)videoW / videoH
        };

        bool rotated = transform is VideoTransform.Rotate90 or VideoTransform.Rotate270;
        double availW = rotated ? bounds.Height : bounds.Width;
        double availH = rotated ? bounds.Width : bounds.Height;
        double availAspect = availW / availH;

        double drawW, drawH;
        if (targetAspect > availAspect)
        {
            drawW = availW;
            drawH = availW / targetAspect;
        }
        else
        {
            drawH = availH;
            drawW = availH * targetAspect;
        }

        double x = (bounds.Width - drawW) / 2.0;
        double y = (bounds.Height - drawH) / 2.0;
        return new Rect(x, y, drawW, drawH);
    }

    private void FreeBuffers()
    {
        lock (_bufferLock)
        {
            FreeBuffersLocked();
        }
    }

    private void FreeBuffersLocked()
    {
        for (int i = 0; i < _buffers.Length; i++)
        {
            if (_buffers[i] != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffers[i]);
                _buffers[i] = IntPtr.Zero;
            }
        }
        _bufferByteSize = 0;
        _hasNewFrame = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DetachPlayer();
        _bitmap?.Dispose();
        _bitmap = null;
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
