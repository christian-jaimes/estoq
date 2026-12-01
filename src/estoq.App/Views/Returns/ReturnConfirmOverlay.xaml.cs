using System.ComponentModel;
using Estoq.App.Controls;
using Estoq.App.ViewModels.Returns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Estoq.App.Views.Returns;

/// <summary>The Returns confirmation shown over the whole pop-up: summary, Confirm, check, then "New return" and Close.</summary>
public sealed partial class ReturnConfirmOverlay : UserControl
{
    public ReturnConfirmOverlay()
    {
        ViewModel = App.Current.Services.GetRequiredService<ReturnsViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public ReturnsViewModel ViewModel { get; }

    /// <summary>Keeps a click on the confirmation from reaching the scrim behind it, which would close the pop-up.</summary>
    private void OnTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    /// <summary>Left button: Cancel back to the form before saving, Close after it. Deferred so the tap finishes before the overlay hides.</summary>
    private void OnLeftClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (ViewModel.IsSaved)
            {
                ViewModel.DoneCommand.Execute(null);
            }
            else
            {
                ViewModel.CancelReviewCommand.Execute(null);
            }
        });

    /// <summary>Right button: Confirm before saving, nothing during the check, New return afterwards.</summary>
    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsReviewing)
        {
            ViewModel.ConfirmCommand.Execute(null);
        }
        else if (ViewModel.IsDone)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ViewModel.NewReturnCommand.Execute(null));
        }
    }

    /// <summary>Moves focus to the main button when the confirmation opens, so Enter confirms and Esc steps back.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReturnsViewModel.IsReviewOpen) && ViewModel.IsReviewOpen)
        {
            DispatcherQueue.TryEnqueue(() => PrimaryButton.Focus(FocusState.Programmatic));
        }
    }

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 1);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => TableRowHover.Set(sender, 0);
}
