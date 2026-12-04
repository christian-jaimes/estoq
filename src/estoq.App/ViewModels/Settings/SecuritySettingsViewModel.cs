using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Infrastructure.Persistence;
using Estoq.UseCases.Security;

namespace Estoq.App.ViewModels.Settings;

/// <summary>
/// Settings > Security (owner only): rotating the database key. The button first asks for a confirmation, then runs the rotation behind the
/// busy pill. Applies at once; nothing here is part of Save changes.
/// </summary>
public sealed partial class SecuritySettingsViewModel(IKeyRotationService rotation, ILocalizer localizer) : ObservableObject
{
    /// <summary>True while the confirmation is showing in place of the Rotate button.</summary>
    [ObservableProperty]
    public partial bool IsConfirming { get; set; }

    [ObservableProperty]
    public partial string ErrorText { get; set; } = string.Empty;

    public bool HasError => ErrorText.Length > 0;

    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    public bool IsNotConfirming => !IsConfirming;

    partial void OnIsConfirmingChanged(bool value) => OnPropertyChanged(nameof(IsNotConfirming));

    [RelayCommand]
    private void Ask()
    {
        ErrorText = string.Empty;
        IsConfirming = true;
    }

    [RelayCommand]
    private void Cancel() => IsConfirming = false;

    [RelayCommand]
    private async Task RotateAsync()
    {
        IsConfirming = false;
        ErrorText = string.Empty;
        try
        {
            await UserFeedback.RunAsync("Busy_RotatingKey", () => Task.Run(rotation.Rotate));
            UserFeedback.Success("Toast_KeyRotated");
        }
        catch (KeyRotationException)
        {
            ErrorText = localizer["Settings_SecurityFailed"];
        }
        catch (PermissionDeniedException)
        {
            ErrorText = localizer["Sales_VoidNotAllowed"];
        }
    }

    public void Reset()
    {
        IsConfirming = false;
        ErrorText = string.Empty;
    }
}
