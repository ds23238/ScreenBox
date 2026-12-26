using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Screenbox.Core.ViewModels;
using Screenbox.UI.Helpers;

namespace Screenbox.App.Controls;

public partial class MiniPlayerControl : UserControl
{
    private PlayerControlsViewModel? _vm;

    public MiniPlayerControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        ActualThemeVariantChanged += (_, _) => UpdateArtwork();

        MiniSeekSlider.AddHandler(PointerPressedEvent, (_, _) => _vm?.BeginSeek(), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        MiniSeekSlider.AddHandler(PointerReleasedEvent, (_, _) => _vm?.EndSeek(MiniSeekSlider.Value), Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as PlayerControlsViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            UpdateArtwork();
            UpdateVolumeIcon();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerControlsViewModel.ThumbnailBytes))
            UpdateArtwork();
        else if (e.PropertyName == nameof(PlayerControlsViewModel.IsMuted))
            UpdateVolumeIcon();
    }

    private void UpdateArtwork()
    {
        if (_vm?.ThumbnailBytes is { Length: > 0 } bytes)
        {
            try
            {
                using MemoryStream ms = new(bytes);
                MiniCoverImage.Source = new Bitmap(ms);
                MiniCoverImage.IsVisible = true;
            }
            catch
            {
                MiniCoverImage.IsVisible = false;
            }

            bool isDark = ActualThemeVariant == ThemeVariant.Dark;
            var blurred = BlurredCoverHelper.CreateBlurredBackground(bytes, isDark);
            BlurOverlay.Background = blurred is not null
                ? new ImageBrush(blurred) { Stretch = Stretch.UniformToFill }
                : null;
        }
        else
        {
            MiniCoverImage.Source = null;
            MiniCoverImage.IsVisible = false;
            BlurOverlay.Background = null;
        }
    }

    private void UpdateVolumeIcon()
    {
        string key = _vm?.IsMuted == true ? "IconMute" : "IconVolume";
        if (Application.Current?.TryFindResource(key, out object? geo) == true && geo is StreamGeometry g)
            VolumeIcon.Data = g;
    }
}
