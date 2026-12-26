using Avalonia;
using Avalonia.Controls;

namespace Screenbox.UI.Controls;

public partial class ContentUnavailableView : UserControl
{
    public static readonly StyledProperty<string> GlyphProperty =
        AvaloniaProperty.Register<ContentUnavailableView, string>(nameof(Glyph), "\uE8B2");

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ContentUnavailableView, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> DescriptionProperty =
        AvaloniaProperty.Register<ContentUnavailableView, string>(nameof(Description), string.Empty);

    public string Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    public ContentUnavailableView()
    {
        InitializeComponent();
        UpdateContent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GlyphProperty || change.Property == TitleProperty || change.Property == DescriptionProperty)
            UpdateContent();
    }

    private void UpdateContent()
    {
        if (IconGlyph is not null) IconGlyph.Text = Glyph;
        if (TitleText is not null) TitleText.Text = Title;
        if (DescriptionText is not null)
        {
            DescriptionText.Text = Description;
            DescriptionText.IsVisible = !string.IsNullOrWhiteSpace(Description);
        }
    }
}
