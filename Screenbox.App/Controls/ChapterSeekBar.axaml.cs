using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Screenbox.Core.Helpers;
using Screenbox.Core.Models;

namespace Screenbox.App.Controls;

public partial class ChapterSeekBar : UserControl
{
    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<ChapterSeekBar, double>(nameof(Minimum), 0d);

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<ChapterSeekBar, double>(nameof(Maximum), 1d);

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ChapterSeekBar, double>(nameof(Value), 0d,
            defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<IEnumerable<ChapterCue>?> ChaptersProperty =
        AvaloniaProperty.Register<ChapterSeekBar, IEnumerable<ChapterCue>?>(nameof(Chapters));

    public static readonly StyledProperty<bool> UseLightForegroundProperty =
        AvaloniaProperty.Register<ChapterSeekBar, bool>(nameof(UseLightForeground), false);

    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public IEnumerable<ChapterCue>? Chapters { get => GetValue(ChaptersProperty); set => SetValue(ChaptersProperty, value); }
    public bool UseLightForeground { get => GetValue(UseLightForegroundProperty); set => SetValue(UseLightForegroundProperty, value); }

    public event EventHandler? SeekStarted;
    public event EventHandler<double>? SeekCompleted;

    private readonly ChapterTrackVisual _trackVisual;
    private INotifyCollectionChanged? _subscribedChapters;
    private bool _syncingFromSlider;
    private bool _syncingToSlider;
    private bool _isDragging;

    public ChapterSeekBar()
    {
        InitializeComponent();

        _trackVisual = new ChapterTrackVisual();
        TrackHost.Children.Add(_trackVisual);

        OverlaySlider.ValueChanged += OnSliderValueChanged;
        OverlaySlider.AddHandler(PointerPressedEvent, OnSeekPointerPressed, RoutingStrategies.Tunnel);
        OverlaySlider.AddHandler(PointerReleasedEvent, OnSeekPointerReleased, RoutingStrategies.Tunnel);
        PointerMoved += OnBarPointerMoved;
        PointerExited += (_, _) => ToolTip.SetIsOpen(this, false);
        ActualThemeVariantChanged += (_, _) => UpdateTrack();

        ToolTip.SetPlacement(this, PlacementMode.Top);
        ToolTip.SetVerticalOffset(this, -6);

        UpdateTrack();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == MinimumProperty)
        {
            OverlaySlider.Minimum = Minimum;
            UpdateTrack();
        }
        else if (change.Property == MaximumProperty)
        {
            OverlaySlider.Maximum = Math.Max(Minimum + 0.001, Maximum);
            UpdateTrack();
        }
        else if (change.Property == ValueProperty)
        {
            if (!_syncingFromSlider)
            {
                _syncingToSlider = true;
                OverlaySlider.Value = Math.Clamp(Value, OverlaySlider.Minimum, OverlaySlider.Maximum);
                _syncingToSlider = false;
            }
            UpdateTrack();
        }
        else if (change.Property == ChaptersProperty)
        {
            if (_subscribedChapters is not null)
                _subscribedChapters.CollectionChanged -= OnChaptersCollectionChanged;
            _subscribedChapters = Chapters as INotifyCollectionChanged;
            if (_subscribedChapters is not null)
                _subscribedChapters.CollectionChanged += OnChaptersCollectionChanged;
            UpdateTrack();
        }
        else if (change.Property == UseLightForegroundProperty)
        {
            UpdateTrack();
        }
    }

    private void OnChaptersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateTrack();

    private void OnSliderValueChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingToSlider) return;
        _syncingFromSlider = true;
        Value = e.NewValue;
        _syncingFromSlider = false;
        UpdateTrack();
    }

    private void OnSeekPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _isDragging = true;
        SeekStarted?.Invoke(this, EventArgs.Empty);
    }

    private void OnSeekPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        SeekCompleted?.Invoke(this, OverlaySlider.Value);
    }

    private void OnBarPointerMoved(object? sender, PointerEventArgs e)
    {
        double w = Bounds.Width;
        if (w <= 1 || Maximum <= Minimum) return;

        double x = Math.Clamp(e.GetPosition(this).X, 0, w);
        double ratio = x / w;
        double seconds = Minimum + ratio * (Maximum - Minimum);
        TimeSpan ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        string tip = FilesHelpers.FormatDuration(ts);

        var chapters = GetSanitizedChapters();
        if (chapters.Count > 0)
        {
            ChapterCue? ch = chapters.LastOrDefault(c => ts >= c.StartTime) ?? chapters[0];
            if (!string.IsNullOrWhiteSpace(ch.Title))
                tip = $"{tip} • {ch.Title}";
        }

        ToolTip.SetTip(this, tip);
    }

    private List<ChapterCue> GetSanitizedChapters()
    {
        if (Chapters is null || Maximum <= 0)
            return [];

        return ChapterHelper.Sanitize(Chapters, TimeSpan.FromSeconds(Maximum));
    }

    private void UpdateTrack()
    {
        bool isDark = UseLightForeground || ActualThemeVariant == ThemeVariant.Dark;
        IBrush trackBrush = new SolidColorBrush(isDark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(70, 0, 0, 0));
        IBrush fillBrush = TryFindAccentBrush() ?? new SolidColorBrush(isDark ? Color.FromRgb(180, 160, 255) : Color.FromRgb(90, 70, 210));

        _trackVisual.Update(Minimum, Maximum, Value, GetSanitizedChapters(), trackBrush, fillBrush);
    }

    private IBrush? TryFindAccentBrush()
    {
        if (Application.Current?.TryFindResource("SystemAccentColorLight2", ActualThemeVariant, out object? c) == true && c is Color col)
            return new SolidColorBrush(col);
        if (Application.Current?.TryFindResource("AccentFillColorDefaultBrush", ActualThemeVariant, out object? b) == true && b is IBrush brush)
            return brush;
        return null;
    }

    private sealed class ChapterTrackVisual : Control
    {
        private double _min;
        private double _max = 1;
        private double _val;
        private IReadOnlyList<ChapterCue> _chapters = [];
        private IBrush _trackBrush = Brushes.Gray;
        private IBrush _fillBrush = Brushes.Purple;

        public void Update(double min, double max, double val, IReadOnlyList<ChapterCue> chapters, IBrush trackBrush, IBrush fillBrush)
        {
            _min = min;
            _max = Math.Max(min + 0.001, max);
            _val = Math.Clamp(val, _min, _max);
            _chapters = chapters;
            _trackBrush = trackBrush;
            _fillBrush = fillBrush;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            double w = Bounds.Width;
            double h = Bounds.Height;
            if (w <= 2 || h <= 0) return;

            const double trackHeight = 4.0;
            const double radius = 2.0;
            double y = (h - trackHeight) / 2.0;
            double range = _max - _min;
            double fillX = ((_val - _min) / range) * w;

            if (_chapters.Count <= 1)
            {
                context.DrawRectangle(_trackBrush, null, new Rect(0, y, w, trackHeight), radius, radius);
                if (fillX > 0.5)
                    context.DrawRectangle(_fillBrush, null, new Rect(0, y, Math.Min(w, fillX), trackHeight), radius, radius);
                return;
            }

            // Build proportional segments with 2px gaps matching upstream ChapterProgressBar
            List<(double StartSec, double EndSec)> segments = [];
            double cursor = 0;
            foreach (ChapterCue ch in _chapters)
            {
                double start = Math.Clamp(ch.StartTime.TotalSeconds, 0, _max);
                double end = ch.Duration > TimeSpan.Zero
                    ? Math.Clamp(start + ch.Duration.TotalSeconds, start, _max)
                    : _max;

                if (start - cursor > 0.5)
                    segments.Add((cursor, start));
                if (end > start)
                {
                    segments.Add((start, end));
                    cursor = end;
                }
            }
            if (_max - cursor > 0.5)
                segments.Add((cursor, _max));

            const double gap = 2.0;
            for (int i = 0; i < segments.Count; i++)
            {
                var (startSec, endSec) = segments[i];
                double segLeft = ((startSec - _min) / range) * w;
                double segRight = ((endSec - _min) / range) * w;
                if (i > 0) segLeft += gap / 2.0;
                if (i < segments.Count - 1) segRight -= gap / 2.0;
                double segW = segRight - segLeft;
                if (segW <= 0.5) continue;

                Rect segRect = new(segLeft, y, segW, trackHeight);
                context.DrawRectangle(_trackBrush, null, segRect, radius, radius);

                if (fillX > segLeft)
                {
                    double activeW = Math.Min(segW, fillX - segLeft);
                    context.DrawRectangle(_fillBrush, null, new Rect(segLeft, y, activeW, trackHeight), radius, radius);
                }
            }
        }
    }
}
