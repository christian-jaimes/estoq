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

    public Visibility SelectionVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(SelectionVisibility));
}
