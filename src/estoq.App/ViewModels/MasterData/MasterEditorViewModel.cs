using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Estoq.App.Services;
using Estoq.Core.Feedback;
using Estoq.Core.MasterData;
using Estoq.UseCases.Security;

namespace Estoq.App.ViewModels.MasterData;

/// <summary>
/// The add and edit pop-up of the Master data page. One form for every kind: name, code, up to four extra text fields, an optional
/// parent (a size's product type, a product type's default category), the "requires size" switch and the active switch.
/// Fields a kind does not have are hidden. Validation happens in <see cref="MasterDataRules"/> and the service; errors land on the field.
/// </summary>
public sealed partial class MasterEditorViewModel : ObservableObject, IScreenReset
{
    private readonly IMasterDataService _service;
    private readonly ILocalizer _localizer;
    private MasterRecord? _original;
    private bool _loading;

    public MasterEditorViewModel(IMasterDataService service, ILocalizer localizer)
    {
        _service = service;
        _localizer = localizer;
        _localizer.LanguageChanged += (_, _) => { if (IsOpen) { ApplyLabels(); } };
    }

    /// <summary>Raised after a successful save with the kind and the identifier of the record, and whether it is new.</summary>
    public event EventHandler<MasterSavedEventArgs>? Saved;

    public ObservableCollection<MasterChoice> ParentChoices { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    public MasterKind Kind { get; private set; }

    public bool IsNew => _original is null;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Code { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Text1 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Text2 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Text3 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Text4 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Label1 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Label2 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Label3 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Label4 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool Show1 { get; set; }

    [ObservableProperty]
    public partial bool Show2 { get; set; }

    [ObservableProperty]
    public partial bool Show3 { get; set; }

    [ObservableProperty]
    public partial bool Show4 { get; set; }

    [ObservableProperty]
    public partial string NameError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CodeError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Error1 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Error2 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Error3 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Error4 { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ParentLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowParent { get; set; }

    [ObservableProperty]
    public partial bool IsParentRequired { get; set; }

    [ObservableProperty]
    public partial MasterChoice? SelectedParent { get; set; }

    [ObservableProperty]
    public partial string ParentError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowFlag { get; set; }

    [ObservableProperty]
    public partial bool Flag { get; set; }

    /// <summary>The active switch is offered when editing; a new record is always active.</summary>
    [ObservableProperty]
    public partial bool ShowActive { get; set; }

    [ObservableProperty]
    public partial bool IsActive { get; set; } = true;

    /// <summary>True for colors: the first text field is the hex value, with a swatch and a picker.</summary>
    [ObservableProperty]
    public partial bool IsColor { get; set; }

    /// <summary>The hex shown in the swatch: the typed value when it is a valid colour, otherwise empty.</summary>
    [ObservableProperty]
    public partial string SwatchHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowOrderHint { get; set; }

    [ObservableProperty]
    public partial string FormError { get; set; } = string.Empty;

    /// <summary>True while the rename confirmation covers the form: the name was changed and products or articles show it.</summary>
    [ObservableProperty]
    public partial bool IsConfirming { get; set; }

    [ObservableProperty]
    public partial string ConfirmTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmBody { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProductsAffected { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ArticlesAffected { get; set; } = string.Empty;

    public string CodeHint => _localizer["MasterData_CodeHint"];

    public string HexPlaceholder => _localizer["MasterData_HexPlaceholder"];

    public string OrderHint => _localizer["MasterData_SizeOrderHint"];

    /// <summary>Opens the form empty for a new record of <paramref name="kind"/>.</summary>
    public void OpenNew(MasterKind kind) => Open(kind, null);

    /// <summary>Opens the form filled with <paramref name="record"/>.</summary>
    public void OpenEdit(MasterRecord record) => Open(record.Kind, record);

    private void Open(MasterKind kind, MasterRecord? record)
    {
        _loading = true;
        IsConfirming = false;
        Kind = kind;
        _original = record;
        var draft = record is null ? MasterDraft.Blank(kind) : MasterDraft.From(record);
        Name = draft.Name;
        Code = draft.Code;
        Text1 = draft.Text1;
        Text2 = draft.Text2;
        Text3 = draft.Text3;
        Text4 = draft.Text4;
        Flag = draft.Flag;
        IsActive = draft.IsActive;
        ClearErrors();

        ParentChoices.Clear();
        ShowParent = MasterFields.HasParent(kind);
        IsParentRequired = MasterFields.ParentRequired(kind);
        if (ShowParent)
        {
            if (!IsParentRequired)
            {
                ParentChoices.Add(new MasterChoice(0, _localizer["MasterData_None"]));
            }

            foreach (var choice in Read(() => _service.Parents(kind, draft.ParentId)) ?? [])
            {
                ParentChoices.Add(choice);
            }

            SelectedParent = ParentChoices.FirstOrDefault(c => c.Id == (draft.ParentId ?? 0)) ?? (IsParentRequired ? null : ParentChoices[0]);
        }
        else
        {
            SelectedParent = null;
        }

        ShowFlag = MasterFields.HasFlag(kind);
        ShowActive = record is not null;
        IsColor = kind == MasterKind.Colors;
        ShowOrderHint = MasterFields.IsOrdered(kind) && record is null;
        _loading = false;
        ApplyLabels();
        UpdateSwatch();
        IsOpen = true;
    }

    private T? Read<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (PermissionDeniedException)
        {
            UserFeedback.Error("MasterData_Err_Denied");
            return default;
        }
    }

    /// <summary>Texts that depend on the language and the kind.</summary>
    private void ApplyLabels()
    {
        var key = MasterKeys.Of(Kind);
        Title = _localizer[(_original is null ? "MasterData_Add_" : "MasterData_Edit_") + key];
        var fields = MasterFields.For(Kind);
        (Label1, Show1) = Describe(fields[0]);
        (Label2, Show2) = Describe(fields[1]);
        (Label3, Show3) = Describe(fields[2]);
        (Label4, Show4) = Describe(fields[3]);
        ParentLabel = _localizer[Kind == MasterKind.Sizes ? "MasterData_Col_ProductType" : "MasterData_Col_DefaultCategory"];
        OnPropertyChanged(nameof(CodeHint));
        OnPropertyChanged(nameof(HexPlaceholder));
        OnPropertyChanged(nameof(OrderHint));
    }

    private (string Label, bool Visible) Describe(MasterField field) => field switch
    {
        MasterField.None => (string.Empty, false),
        MasterField.Department => (_localizer["MasterData_Col_Department"], true),
        MasterField.Description => (_localizer["MasterData_Col_Description"], true),
        MasterField.Slug => (_localizer["MasterData_Col_Slug"], true),
        MasterField.CountryOfOrigin => (_localizer["MasterData_Col_Country"], true),
        MasterField.PriceTier => (_localizer["MasterData_Col_PriceTier"], true),
        MasterField.DefaultSupplier => (_localizer["MasterData_Col_Supplier"], true),
        MasterField.Website => (_localizer["MasterData_Col_Website"], true),
        MasterField.Hex => (_localizer["MasterData_Col_Hex"], true),
        MasterField.ColorFamily => (_localizer["MasterData_Col_Family"], true),
        MasterField.Finish => (_localizer["MasterData_Col_Finish"], true),
        _ => (string.Empty, false),
    };

    private void ClearErrors()
    {
        NameError = CodeError = Error1 = Error2 = Error3 = Error4 = ParentError = FormError = string.Empty;
    }

    partial void OnNameChanged(string value) => EditedField(() => NameError = string.Empty);

    partial void OnCodeChanged(string value) => EditedField(() => CodeError = string.Empty);

    partial void OnText1Changed(string value) => EditedField(() => { Error1 = string.Empty; UpdateSwatch(); });

    partial void OnText2Changed(string value) => EditedField(() => Error2 = string.Empty);

    partial void OnText3Changed(string value) => EditedField(() => Error3 = string.Empty);

    partial void OnText4Changed(string value) => EditedField(() => Error4 = string.Empty);

    partial void OnSelectedParentChanged(MasterChoice? value) => EditedField(() => ParentError = string.Empty);

    private void EditedField(Action clear)
    {
        if (!_loading)
        {
            clear();
            FormError = string.Empty;
        }
    }

    private void UpdateSwatch() => SwatchHex = IsColor ? MasterDataRules.NormalizeHex(Text1) ?? string.Empty : string.Empty;

    /// <summary>The colour picked in the flyout: written to the hex field.</summary>
    public void ApplyPickedColor(string hex) => Text1 = hex.ToUpperInvariant();

    /// <summary>Cancel closes the pop-up; while the rename confirmation shows, it only goes back to the form.</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (IsConfirming)
        {
            IsConfirming = false;
            return;
        }

        IsOpen = false;
    }

    [RelayCommand]
    private void BackToEdit() => IsConfirming = false;

    /// <summary>Save checks the form; a changed name that products or articles show asks for confirmation first, anything else saves.</summary>
    [RelayCommand]
    private void Save()
    {
        var draft = BuildDraft();
        var invalid = MasterDataRules.Validate(draft);
        if (invalid != MasterError.None)
        {
            ShowError(invalid);
            return;
        }

        if (_original is { } original && MasterDataRules.IsRename(original.Name, draft.Name) && AskToConfirmRename(original, draft))
        {
            return;
        }

        Commit(draft);
    }

    /// <summary>The person confirmed the rename: save it.</summary>
    [RelayCommand]
    private void ConfirmRename()
    {
        IsConfirming = false;
        Commit(BuildDraft());
    }

    /// <summary>Counts what the rename touches (from the database) and shows the confirmation. False when nothing uses the record.</summary>
    private bool AskToConfirmRename(MasterRecord original, MasterDraft draft)
    {
        var impact = Read(() => _service.RenameImpact(original.Kind, original.Id));
        if (impact is null || impact.IsEmpty)
        {
            return false;
        }

        var newName = draft.Name.Trim();
        ConfirmTitle = _localizer.Format("MasterData_RenameTitle", original.Name);
        ConfirmBody = _localizer.Format("MasterData_RenameBody", original.Name, newName);
        ProductsAffected = _localizer.Format("MasterData_RenameProducts", impact.Products);
        ArticlesAffected = _localizer.Format("MasterData_RenameArticles", impact.Articles);
        IsConfirming = true;
        return true;
    }

    private void Commit(MasterDraft draft)
    {
        MasterSaveResult result;
        try
        {
            result = _service.Save(draft);
        }
        catch (PermissionDeniedException)
        {
            UserFeedback.Error("MasterData_Err_Denied");
            IsOpen = false;
            return;
        }

        if (!result.IsOk)
        {
            ShowError(result.Error);
            return;
        }

        var isNew = _original is null;
        IsConfirming = false;
        IsOpen = false;
        UserFeedback.Show(ToastKind.Success, _localizer.Format(isNew ? "Toast_MasterAdded" : "Toast_MasterSaved", draft.Name.Trim()));
        Saved?.Invoke(this, new MasterSavedEventArgs(Kind, result.Id, isNew));
    }

    private MasterDraft BuildDraft() => new(
        Kind, _original?.Id ?? 0, Name, Code, Text1, Text2, Text3, Text4,
        SelectedParent is { Id: > 0 } parent ? parent.Id : null,
        Flag,
        _original is null || IsActive);

    private void ShowError(MasterError error)
    {
        var message = error switch
        {
            MasterError.NameRequired => _localizer["MasterData_Err_NameRequired"],
            MasterError.NameTooLong => _localizer.Format("MasterData_Err_NameTooLong", MasterDataRules.MaxNameLength),
            MasterError.CodeInvalid => _localizer.Format("MasterData_Err_CodeInvalid", MasterDataRules.MaxCodeLength),
            MasterError.HexInvalid => _localizer["MasterData_Err_HexInvalid"],
            MasterError.ParentRequired => _localizer["MasterData_Err_ParentRequired"],
            MasterError.WebsiteInvalid => _localizer["MasterData_Err_WebsiteInvalid"],
            MasterError.NameTaken => _localizer["MasterData_Err_NameTaken"],
            MasterError.CodeTaken => _localizer["MasterData_Err_CodeTaken"],
            MasterError.InUse => _localizer["MasterData_Err_InUse"],
            _ => _localizer["MasterData_Err_NotFound"],
        };

        switch (error)
        {
            case MasterError.NameRequired or MasterError.NameTooLong or MasterError.NameTaken:
                NameError = message;
                break;
            case MasterError.CodeInvalid or MasterError.CodeTaken:
                CodeError = message;
                break;
            case MasterError.ParentRequired:
                ParentError = message;
                break;
            case MasterError.HexInvalid or MasterError.WebsiteInvalid:
                var slot = MasterFields.For(Kind).ToList().IndexOf(error == MasterError.HexInvalid ? MasterField.Hex : MasterField.Website);
                (slot switch { 0 => (Action)(() => Error1 = message), 1 => () => Error2 = message, 2 => () => Error3 = message, _ => () => Error4 = message })();
                break;
            default:
                FormError = message;
                break;
        }
    }

    public void ResetForSignOut()
    {
        IsOpen = false;
        IsConfirming = false;
        _original = null;
        _loading = true;
        Name = Code = Text1 = Text2 = Text3 = Text4 = string.Empty;
        ParentChoices.Clear();
        SelectedParent = null;
        ClearErrors();
        _loading = false;
    }
}

public sealed class MasterSavedEventArgs(MasterKind kind, int id, bool isNew) : EventArgs
{
    public MasterKind Kind { get; } = kind;

    public int Id { get; } = id;

    public bool IsNew { get; } = isNew;
}
