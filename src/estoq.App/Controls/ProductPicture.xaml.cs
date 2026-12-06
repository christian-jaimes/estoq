using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Estoq.App.Controls;

/// <summary>
/// A product picture (docs/features/add-product.md, "Product images"): the file at <see cref="FilePath"/> decoded at <see cref="DecodeWidth"/> pixels,
/// or the first-letter tile when there is no file or it cannot be read. Lists give the thumbnail file, the detail card the full-size one.
/// The picture is only requested once the control is on screen, so a long list decodes just the rows that show.
/// </summary>
public sealed partial class ProductPicture : UserControl
{
    public static readonly DependencyProperty FilePathProperty =
        DependencyProperty.Register(nameof(FilePath), typeof(string), typeof(ProductPicture), new PropertyMetadata(null, OnSourceChanged));

    public static readonly DependencyProperty InitialProperty =
        DependencyProperty.Register(nameof(Initial), typeof(string), typeof(ProductPicture), new PropertyMetadata(string.Empty, OnInitialChanged));

    public static readonly DependencyProperty DecodeWidthProperty =
        DependencyProperty.Register(nameof(DecodeWidth), typeof(int), typeof(ProductPicture), new PropertyMetadata(100, OnSourceChanged));

    private int _version;

    public ProductPicture()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    /// <summary>Full path of the image file; null shows the tile.</summary>
    public string? FilePath
    {
        get => (string?)GetValue(FilePathProperty);
        set => SetValue(FilePathProperty, value);
    }

    /// <summary>The letter shown on the tile.</summary>
    public string Initial
    {
        get => (string)GetValue(InitialProperty);
        set => SetValue(InitialProperty, value);
    }

    /// <summary>Width in pixels the image is decoded at; use about twice the displayed size.</summary>
    public int DecodeWidth
    {
        get => (int)GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    private static void OnInitialChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ProductPicture)d).InitialText.Text = (string?)e.NewValue ?? string.Empty;

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ProductPicture)d).Refresh();

    private void Refresh()
    {
        var version = ++_version;
        Tile.CornerRadius = CornerRadius;
        Picture.CornerRadius = CornerRadius;
        Picture.Visibility = Visibility.Collapsed;
        Picture.Background = null;
        if (!IsLoaded || string.IsNullOrEmpty(FilePath) || !Uri.TryCreate(FilePath, UriKind.Absolute, out var uri))
        {
            return;
        }

        var bitmap = new BitmapImage { DecodePixelWidth = DecodeWidth, DecodePixelType = DecodePixelType.Logical };
        bitmap.ImageOpened += (_, _) =>
        {
            if (version != _version) return;
            Picture.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
            Picture.Visibility = Visibility.Visible;
        };
        bitmap.UriSource = uri;
    }
}
