using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Estoq.App.ViewModels.AddProduct;

/// <summary>
/// A picture in the pop-up: a stored one (<see cref="ImageId"/> set, <see cref="Path"/> its full-size file) or a file just picked
/// (<see cref="ImageId"/> null, <see cref="Path"/> the original). The preview is for the pop-up.
/// </summary>
public sealed partial class ProductImageViewModel : ObservableObject
{
    public ProductImageViewModel(
        string path,
        ImageSource? preview,
        Action<ProductImageViewModel> select,
        Action<ProductImageViewModel> remove,
        string? imageId = null)
    {
        Path = path;
        ImageId = imageId;
        Preview = preview;
        SelectCommand = new RelayCommand(() => select(this));
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public string Path { get; }

    /// <summary>Identifier of the stored picture, or null for a file that is imported on save.</summary>
    public string? ImageId { get; }

    public ImageSource? Preview { get; }

    public IRelayCommand SelectCommand { get; }

    public IRelayCommand RemoveCommand { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>The variant row this picture shows (for example the black one); null means the product as a whole.</summary>
    [ObservableProperty]
    public partial VariantRowViewModel? LinkedRow { get; set; }

    public Visibility LinkVisibility => LinkedRow is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Colour of the linked variant for the dot on the thumbnail (null when it has no colour or the picture is not linked).</summary>
    public Brush? LinkBrush => LinkedRow?.SwatchBrush;

    partial void OnLinkedRowChanged(VariantRowViewModel? value)
    {
        OnPropertyChanged(nameof(LinkVisibility));
        OnPropertyChanged(nameof(LinkBrush));
    }

    /// <summary>True for the first picture of the list: the main one, shown in lists and the cart.</summary>
    [ObservableProperty]
    public partial bool IsMain { get; set; }

    public Visibility SelectionVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;

    public Visibility MainVisibility => IsMain ? Visibility.Visible : Visibility.Collapsed;

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(SelectionVisibility));

    partial void OnIsMainChanged(bool value) => OnPropertyChanged(nameof(MainVisibility));
}
